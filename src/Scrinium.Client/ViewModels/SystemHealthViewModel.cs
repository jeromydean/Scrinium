using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The System status page (ADMIN-1): the problems first, then the services, a live chart, uploads per day, time per
/// stage, the API's searches (ADMIN-4), the processing queue, the outbox with its dead letters, and capacity. While the page is shown
/// (<see cref="IsShown"/>) it asks for the health snapshot every <see cref="PollInterval"/> and keeps the live chart's
/// points for <see cref="LiveWindow"/>; the charts by day and the dead letters every <see cref="SlowPollInterval"/>.
/// Hiding the page stops it and forgets the live chart; <see cref="RefreshNowCommand"/> asks for everything at once. Retrying
/// dead letters and removing processes that aren't running (ADMIN-7) need <see cref="CanMaintain"/> and a confirmation.
/// </summary>
public sealed partial class SystemHealthViewModel : ObservableObject, IDisposable
{
  /// <summary>How often the snapshot is asked for while the page is shown.</summary>
  public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

  /// <summary>How often the charts by day and the dead letters are asked for.</summary>
  public static readonly TimeSpan SlowPollInterval = TimeSpan.FromSeconds(30);

  /// <summary>How far back the live chart reaches.</summary>
  public static readonly TimeSpan LiveWindow = TimeSpan.FromMinutes(30);

  /// <summary>The days of the uploads chart.</summary>
  public const int UploadDayCount = 14;

  /// <summary>The days the stage times cover.</summary>
  public const int StageDayCount = 7;

  /// <summary>The outbox consumer whose backlog is the search index's.</summary>
  public const string SearchIndexer = "search-indexer";

  /// <summary>The most processes one removal takes (the API's limit).</summary>
  public const int MaxRemovedServices = 500;

  // The API's name among the instances' services.
  private const string ApiService = "api";

  private readonly IScriniumApiClient _apiClient;
  private readonly TimeProvider _timeProvider;
  private CancellationTokenSource? _polling;
  private DateTimeOffset? _lastSlowRefresh;

  // Counts removals: an answer asked for before one still lists what it removed.
  private int _removals;

  public SystemHealthViewModel(IScriniumApiClient apiClient, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _timeProvider = timeProvider;
  }

  /// <summary>Raised when a button leads elsewhere: another page, the Processing screen, or the Services list.</summary>
  public event EventHandler<HealthNavigation>? NavigationRequested;

  /// <summary>What is wrong, worst first.</summary>
  public ObservableCollection<HealthProblemItem> Problems { get; } = [];

  /// <summary>One row per process.</summary>
  public ObservableCollection<ServiceRowItem> Services { get; } = [];

  /// <summary>The live chart's points, oldest first, at most <see cref="LiveWindow"/> old.</summary>
  public ObservableCollection<LivePoint> LivePoints { get; } = [];

  /// <summary>The search charts' points, oldest first (ADMIN-4). The API keeps them, so every poll replaces them all.</summary>
  [ObservableProperty]
  public partial IReadOnlyList<SearchActivityPoint> SearchPoints { get; private set; } = [];

  /// <summary>The searches as the API sent them, or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  public partial SearchActivityReport? SearchReport { get; private set; }

  /// <summary>"Last minute: 24 searches · 41 ms average", or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  public partial string? SearchLastMinuteText { get; private set; }

  /// <summary>"Last 30 minutes: 612 searches · 47 ms average", or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  public partial string? SearchWindowText { get; private set; }

  /// <summary>Where a search's average time went, or <c>null</c> without searches.</summary>
  [ObservableProperty]
  public partial string? SearchBreakdownText { get; private set; }

  /// <summary>Which API process counted, or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  public partial string? SearchInstanceText { get; private set; }

  /// <summary>That other API instances aren't counted, or <c>null</c> when only one runs.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSearchReplicaWarning))]
  public partial string? SearchReplicaWarning { get; private set; }

  /// <summary><c>true</c> when <see cref="SearchReplicaWarning"/> is set.</summary>
  public bool HasSearchReplicaWarning => SearchReplicaWarning is not null;

  /// <summary>Uploads per day, oldest first.</summary>
  [ObservableProperty]
  public partial IReadOnlyList<UploadDayStats> UploadDays { get; private set; } = [];

  /// <summary>Time per stage, in processing order.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasStageTimes))]
  public partial IReadOnlyList<StageTimeStats> StageTimes { get; private set; } = [];

  /// <summary><c>true</c> when some stage finished in the period.</summary>
  public bool HasStageTimes => StageTimes.Count > 0;

  /// <summary>The processing queue, or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(OldestWaitText))]
  public partial ProcessingBacklog? Processing { get; private set; }

  /// <summary>"Oldest waiting 3 min", or <c>null</c> when nothing waits.</summary>
  public string? OldestWaitText => Processing?.OldestWaitingSince is { } since
    ? "Oldest waiting " + HealthText.For(_timeProvider.GetUtcNow().UtcDateTime - DateTime.SpecifyKind(since, DateTimeKind.Utc))
    : null;

  /// <summary>Each outbox consumer's queue.</summary>
  public ObservableCollection<OutboxConsumer> Outbox { get; } = [];

  /// <summary>The processing queue per stage: "3 waiting · 1 running".</summary>
  public ObservableCollection<InfoRow> StageRows { get; } = [];

  /// <summary>The stuck jobs; each row's <see cref="InfoRow.Source"/> is the <see cref="StuckJob"/>.</summary>
  public ObservableCollection<InfoRow> StuckRows { get; } = [];

  /// <summary>The failed uploads of the last 7 days by stage and reason.</summary>
  public ObservableCollection<InfoRow> FailureRows { get; } = [];

  /// <summary>The outbox consumers: "12 waiting · 0 dead", with the oldest wait and the last hour.</summary>
  public ObservableCollection<InfoRow> OutboxRows { get; } = [];

  /// <summary>The dead deliveries by reason; each row's <see cref="InfoRow.Source"/> is the <see cref="DeadLetterGroup"/>.</summary>
  public ObservableCollection<InfoRow> DeadLetterRows { get; } = [];

  /// <summary>The search nodes' disks, marked at or past a watermark.</summary>
  public ObservableCollection<InfoRow> NodeRows { get; } = [];

  /// <summary>The largest tables.</summary>
  public ObservableCollection<InfoRow> TableRows { get; } = [];

  /// <summary>"Database 1.2 GB", or "Database size unknown".</summary>
  [ObservableProperty]
  public partial string? DatabaseText { get; private set; }

  /// <summary>"Disk watermarks: 85% · 90% · 95% (flood stage)", or <c>null</c> when unknown.</summary>
  [ObservableProperty]
  public partial string? WatermarksText { get; private set; }

  /// <summary><c>true</c> when nothing is stuck.</summary>
  [ObservableProperty]
  public partial bool HasNoStuckJobs { get; private set; } = true;

  /// <summary><c>true</c> when no upload failed in the last 7 days.</summary>
  [ObservableProperty]
  public partial bool HasNoFailures { get; private set; } = true;

  /// <summary>The dead deliveries by reason, largest first.</summary>
  public ObservableCollection<DeadLetterGroup> DeadLetterGroups { get; } = [];

  /// <summary><c>true</c> while some delivery is dead.</summary>
  [ObservableProperty]
  public partial bool HasDeadLetters { get; private set; }

  /// <summary>Disk and database size, or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  public partial CapacityReport? Capacity { get; private set; }

  /// <summary>"Last checked 14:02:31", or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  public partial string? CheckedText { get; private set; }

  /// <summary><c>true</c> when the last answer listed no problem.</summary>
  [ObservableProperty]
  public partial bool IsAllFine { get; private set; }

  /// <summary>Why the last request failed, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError))]
  public partial string? Error { get; private set; }

  /// <summary><c>true</c> when <see cref="Error"/> is set.</summary>
  public bool HasError => Error is not null;

  /// <summary><c>true</c> when the caller has <c>system.maintain</c> (set by the shell): the Retry and Remove buttons work.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(RetryToolTip), nameof(RemoveToolTip))]
  [NotifyCanExecuteChangedFor(nameof(AskRetryCommand), nameof(AskRemoveCommand), nameof(AskRemoveAllCommand))]
  public partial bool CanMaintain { get; set; }

  /// <summary>The Retry buttons' tooltip: why they are disabled, or what they do.</summary>
  public string RetryToolTip => CanMaintain ? "Try these deliveries again" : HealthText.NeedsMaintain;

  /// <summary>The retry waiting for confirmation, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsConfirmingRetry))]
  public partial RetryChoice? PendingRetry { get; private set; }

  /// <summary><c>true</c> while a retry waits for confirmation.</summary>
  public bool IsConfirmingRetry => PendingRetry is not null;

  /// <summary>What the last retry did, e.g. "12 deliveries will be tried again.", or <c>null</c>.</summary>
  [ObservableProperty]
  public partial string? RetryResult { get; private set; }

  /// <summary>The Remove buttons' tooltip: why they are disabled, or what they do.</summary>
  public string RemoveToolTip => CanMaintain ? "Remove from this list; a process that reports again comes back" : HealthText.NeedsMaintain;

  /// <summary><c>true</c> when a listed process isn't running, so there is something to remove.</summary>
  [ObservableProperty]
  public partial bool HasRemovableServices { get; private set; }

  /// <summary>The removal waiting for confirmation, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsConfirmingRemove))]
  public partial RemoveChoice? PendingRemove { get; private set; }

  /// <summary><c>true</c> while a removal waits for confirmation.</summary>
  public bool IsConfirmingRemove => PendingRemove is not null;

  /// <summary>What the last removal did, e.g. "3 services removed.", or <c>null</c>.</summary>
  [ObservableProperty]
  public partial string? RemoveResult { get; private set; }

  /// <summary><c>true</c> while the page is shown and the caller may see it (set by the shell); starts and stops the polling.</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; }

  partial void OnIsShownChanged(bool value)
  {
    CancelPolling();
    LivePoints.Clear();
    _lastSlowRefresh = null;
    if (value)
    {
      _polling = new CancellationTokenSource();

      // Not awaited: it runs until hidden. Never faults.
      _ = PollAsync(_polling.Token);
    }
  }

  /// <summary>Asks for the snapshot once and adds a live point; the charts by day and the dead letters too when due or <paramref name="all"/>. Never throws for an API problem.</summary>
  public async Task RefreshAsync(bool all = false, CancellationToken ct = default)
  {
    DateTimeOffset now = _timeProvider.GetUtcNow();
    int removals = _removals;
    try
    {
      HealthReport report = await _apiClient.GetHealthAsync(ct);
      if (removals != _removals)
      {
        // Asked before a removal, so it may still list what is gone. The removal refreshes the page itself.
        return;
      }

      Show(report, now);
      if (all || _lastSlowRefresh is null || now - _lastSlowRefresh >= SlowPollInterval)
      {
        _lastSlowRefresh = now;
        await RefreshSlowAsync(ct);
      }

      Error = null;
    }
    catch (ScriniumApiException ex)
    {
      Error = ex.Message;
    }
  }

  /// <summary>Stops polling and forgets everything (sign-out).</summary>
  public void Clear()
  {
    IsShown = false;
    LivePoints.Clear();
    Problems.Clear();
    Services.Clear();
    Outbox.Clear();
    DeadLetterGroups.Clear();
    StageRows.Clear();
    StuckRows.Clear();
    FailureRows.Clear();
    OutboxRows.Clear();
    DeadLetterRows.Clear();
    NodeRows.Clear();
    TableRows.Clear();
    DatabaseText = null;
    WatermarksText = null;
    SearchReport = null;
    SearchPoints = [];
    SearchLastMinuteText = null;
    SearchWindowText = null;
    SearchBreakdownText = null;
    SearchInstanceText = null;
    SearchReplicaWarning = null;
    HasDeadLetters = false;
    UploadDays = [];
    StageTimes = [];
    Processing = null;
    Capacity = null;
    CheckedText = null;
    IsAllFine = false;
    Error = null;
    PendingRetry = null;
    RetryResult = null;
    HasRemovableServices = false;
    PendingRemove = null;
    RemoveResult = null;
  }

  /// <summary>Stops polling.</summary>
  public void Dispose() => CancelPolling();

  /// <summary>Follows a problem's button.</summary>
  [RelayCommand]
  private void Act(HealthProblemItem? item)
  {
    switch (item?.Problem.Action)
    {
      case "start-rebuild":
        NavigationRequested?.Invoke(this, HealthNavigation.StartRebuild);
        break;
      case "open-search-index":
        NavigationRequested?.Invoke(this, HealthNavigation.SearchIndex);
        break;
      case "open-processing":
        NavigationRequested?.Invoke(this, HealthNavigation.FailedUploads);
        break;
      case "open-services":
        NavigationRequested?.Invoke(this, HealthNavigation.Services);
        break;
      case "retry-dead-letters":
        AskRetry(null);
        break;
      default:
        break;
    }
  }

  /// <summary>Opens the Processing screen at the uploads in progress (a stuck job's Open in Processing).</summary>
  [RelayCommand]
  private void OpenStuckJob() => NavigationRequested?.Invoke(this, HealthNavigation.UploadsInProgress);

  /// <summary>Asks to retry a reason's dead deliveries, or all of them for <c>null</c>; <see cref="ConfirmRetryCommand"/> does it.</summary>
  [RelayCommand(CanExecute = nameof(CanMaintain))]
  private void AskRetry(DeadLetterGroup? group)
  {
    if (!CanMaintain)
    {
      return;
    }

    int count = group?.Count ?? DeadLetterGroups.Sum(g => g.Count);
    RetryResult = null;
    PendingRetry = new RetryChoice(group?.Key, count);
  }

  /// <summary>Retries what <see cref="PendingRetry"/> names.</summary>
  [RelayCommand]
  private async Task ConfirmRetryAsync(CancellationToken ct)
  {
    if (PendingRetry is not { } choice || !CanMaintain)
    {
      return;
    }

    PendingRetry = null;
    try
    {
      int retried = await _apiClient.RetryDeadLettersAsync(choice.Group, ct);
      RetryResult = HealthText.Deliveries(retried) + " will be tried again.";
      await RefreshAsync(all: true, ct);
    }
    catch (ScriniumApiException ex)
    {
      RetryResult = ex.Message;
    }
  }

  /// <summary>Drops the retry waiting for confirmation.</summary>
  [RelayCommand]
  private void CancelRetry() => PendingRetry = null;

  /// <summary>Loads the whole page again now, the slow parts included (the Refresh button).</summary>
  [RelayCommand]
  private Task RefreshNowAsync(CancellationToken ct) => RefreshAsync(all: true, ct);

  /// <summary>Asks to remove one process that isn't running; <see cref="ConfirmRemoveCommand"/> does it.</summary>
  [RelayCommand(CanExecute = nameof(CanMaintain))]
  private void AskRemove(ServiceRowItem? row)
  {
    if (!CanMaintain || row is not { CanRemove: true })
    {
      return;
    }

    RemoveResult = null;
    PendingRemove = RemoveChoice.One(row);
  }

  /// <summary>Asks to remove every listed process that isn't running; <see cref="ConfirmRemoveCommand"/> does it.</summary>
  [RelayCommand(CanExecute = nameof(CanMaintain))]
  private void AskRemoveAll()
  {
    List<ServiceRowItem> rows = Services.Where(s => s.CanRemove).Take(MaxRemovedServices).ToList();
    if (!CanMaintain || rows.Count == 0)
    {
      return;
    }

    RemoveResult = null;
    PendingRemove = RemoveChoice.All(rows);
  }

  /// <summary>Removes what <see cref="PendingRemove"/> names, then refreshes the page.</summary>
  [RelayCommand]
  private async Task ConfirmRemoveAsync(CancellationToken ct)
  {
    if (PendingRemove is not { } choice || !CanMaintain)
    {
      return;
    }

    PendingRemove = null;
    try
    {
      int removed = await _apiClient.RemoveInstancesAsync(choice.InstanceIds, ct);
      _removals++;
      await RefreshAsync(all: true, ct);

      // What is still listed reported again before it could be removed.
      int kept = HasError ? 0 : Services.Count(s => choice.InstanceIds.Contains(s.Instance.InstanceId));
      RemoveResult = HealthText.Services(removed) + " removed."
        + (kept == 0 ? string.Empty : " " + HealthText.Services(kept) + (kept == 1 ? " is" : " are") + " running again and stayed.");
    }
    catch (ScriniumApiException ex)
    {
      RemoveResult = ex.Message;
    }
  }

  /// <summary>Drops the removal waiting for confirmation.</summary>
  [RelayCommand]
  private void CancelRemove() => PendingRemove = null;

  private void Show(HealthReport report, DateTimeOffset now)
  {
    TimeZoneInfo zone = _timeProvider.LocalTimeZone;
    Replace(Problems, report.Problems.Select(p => new HealthProblemItem(p, HealthText.Since(p.Since, now, zone))));
    IsAllFine = report.Problems.Count == 0;
    string? usual = ServiceRowItem.UsualVersion(report.Instances);
    Replace(
      Services,
      report.Instances
        .OrderBy(i => ServiceOrder(i.Service))
        .ThenBy(i => i.Host, StringComparer.Ordinal)
        .ThenBy(i => i.InstanceId, StringComparer.Ordinal)
        .Select(i => new ServiceRowItem(i, usual, report.LatestAppliedMigration, now)));
    HasRemovableServices = Services.Any(s => s.CanRemove);
    Replace(Outbox, report.Outbox);
    Processing = report.Processing;
    Capacity = report.Capacity;
    ShowRows(report, now);
    ShowSearches(report.Searches, now, zone);
    CheckedText = HealthText.CheckedAt(report.CheckedAt, zone);

    DateTimeOffset at = new(DateTime.SpecifyKind(report.CheckedAt, DateTimeKind.Utc));
    int backlog = report.Outbox.Where(o => o.Consumer == SearchIndexer).Sum(o => o.Pending);
    LivePoints.Add(new LivePoint(at, TimeZoneInfo.ConvertTime(at, zone).DateTime, backlog, report.Processing.Waiting, report.Processing.Running));
    while (LivePoints.Count > 0 && LivePoints[0].At < at - LiveWindow)
    {
      LivePoints.RemoveAt(0);
    }
  }

  private void ShowSearches(SearchActivityReport report, DateTimeOffset now, TimeZoneInfo zone)
  {
    int liveApiInstances = Services.Count(s => s.IsLive && s.Instance.Service == ApiService);
    SearchActivitySummary summary = SearchActivitySummary.Of(report, liveApiInstances, now, zone);
    SearchReport = report;
    SearchPoints = summary.Points;
    SearchLastMinuteText = summary.LastMinuteText;
    SearchWindowText = summary.WindowText;
    SearchBreakdownText = summary.BreakdownText;
    SearchInstanceText = summary.InstanceText;
    SearchReplicaWarning = summary.ReplicaWarning;
  }

  private async Task RefreshSlowAsync(CancellationToken ct)
  {
    string zone = HealthText.IanaId(_timeProvider.LocalTimeZone);
    OutboxReport outbox = await _apiClient.GetOutboxAsync(ct);
    Replace(DeadLetterGroups, outbox.DeadLetterGroups);
    HasDeadLetters = DeadLetterGroups.Count > 0;
    DateTimeOffset now = _timeProvider.GetUtcNow();
    Replace(
      DeadLetterRows,
      outbox.DeadLetterGroups.Select(g => new InfoRow(g.Sample, HealthText.Deliveries(g.Count), "last " + HealthText.Ago(g.LastSeen, now) + " · " + string.Join(", ", g.MessageTypes), Source: g)));
    UploadDays = (await _apiClient.GetUploadStatsAsync(UploadDayCount, zone, ct)).Days;
    StageTimes = (await _apiClient.GetStageTimesAsync(StageDayCount, zone, ct)).Stages;
  }

  private void ShowRows(HealthReport report, DateTimeOffset now)
  {
    ProcessingBacklog processing = report.Processing;
    Replace(
      StageRows,
      processing.Stages.Select(s => new InfoRow(
        HealthText.Stage(s.Stage),
        $"{s.Waiting} waiting · {s.Running} running",
        s.BackingOff == 0 ? null : $"{s.BackingOff} waiting to try again")));
    Replace(
      StuckRows,
      processing.Stuck.Select(j => new InfoRow(
        HealthText.Stage(j.Stage),
        "stuck for " + HealthText.For(now.UtcDateTime - DateTime.SpecifyKind(j.StuckSince, DateTimeKind.Utc)),
        j.LeaseLosses == 0 ? null : j.LeaseLosses == 1 ? "a processing worker stopped answering once" : $"processing workers stopped answering {j.LeaseLosses} times",
        IsWarning: true,
        Source: j)));
    HasNoStuckJobs = StuckRows.Count == 0;
    Replace(
      FailureRows,
      processing.Failures.Select(f => new InfoRow(
        HealthText.Stage(f.Stage) + ": " + f.Reason,
        f.Count == 1 ? "1 upload" : $"{f.Count} uploads",
        "last " + HealthText.Ago(f.LastSeen, now))));
    HasNoFailures = FailureRows.Count == 0;
    Replace(
      OutboxRows,
      report.Outbox.Select(o => new InfoRow(
        o.Consumer,
        $"{o.Pending} waiting · {o.Dead} not delivered",
        (o.OldestPendingAt is { } oldest ? "oldest " + HealthText.Ago(oldest, now) + " · " : string.Empty) + $"{o.ProcessedLastHour} in the last hour",
        IsWarning: o.Dead > 0)));

    CapacityReport capacity = report.Capacity;
    Replace(
      NodeRows,
      capacity.Nodes.Select(n => new InfoRow(
        n.Name,
        string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0}% used", n.UsedPercent),
        HealthText.Size(n.FreeBytes) + " free" + (n.Level == "fine" ? string.Empty : " · past the " + n.Level.Replace('-', ' ') + " watermark"),
        IsWarning: n.Level != "fine")));
    Replace(TableRows, capacity.LargestTables.Select(t => new InfoRow(t.Name, HealthText.Size(t.Bytes))));
    DatabaseText = capacity.DatabaseBytes is { } bytes ? "Database " + HealthText.Size(bytes) : "Database size unknown";
    WatermarksText = capacity is { LowWatermark: { } low, HighWatermark: { } high, FloodStageWatermark: { } flood }
      ? $"Disk watermarks: {low} low · {high} high · {flood} flood stage"
      : null;
  }

  private static int ServiceOrder(string service) => service switch
  {
    ApiService => 0,
    "worker" => 1,
    "processing" => 2,
    _ => 3,
  };

  private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
  {
    target.Clear();
    foreach (T item in items)
    {
      target.Add(item);
    }
  }

  private void CancelPolling()
  {
    if (_polling is null)
    {
      return;
    }

    _polling.Cancel();
    _polling.Dispose();
    _polling = null;
  }

  private async Task PollAsync(CancellationToken ct)
  {
    try
    {
      while (!ct.IsCancellationRequested)
      {
        await RefreshAsync(false, ct);
        await Task.Delay(PollInterval, _timeProvider, ct);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Hidden.
    }
  }
}