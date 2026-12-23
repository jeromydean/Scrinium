using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;
using Scrinium.Client.Health;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The Search index page (ADMIN-1): the alias and its index against the database's counts, the mapping, the editable
/// settings, the cluster's nodes and shards, the rebuild (a dialog to start it, its progress, Cancel) and the last
/// rebuilds. While shown (<see cref="IsShown"/>) it refreshes every <see cref="PollInterval"/>. Every action needs
/// <see cref="CanMaintain"/> and a confirmation.
/// </summary>
public sealed partial class SearchIndexViewModel : ObservableObject, IDisposable
{
  /// <summary>How often the page refreshes while shown.</summary>
  public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

  private readonly IScriniumApiClient _apiClient;
  private readonly TimeProvider _timeProvider;
  private CancellationTokenSource? _polling;
  private bool _settingsEdited;

  public SearchIndexViewModel(IScriniumApiClient apiClient, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _timeProvider = timeProvider;
  }

  /// <summary>The index as last read, or <c>null</c> before the first answer.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(
    nameof(HasReport), nameof(IndexText), nameof(CreatedText), nameof(SheetsText), nameof(BundlesText), nameof(SizeText),
    nameof(ShardsText), nameof(MappingText), nameof(IsMappingOutOfDate), nameof(MappingProblem), nameof(ActiveRebuild),
    nameof(IsRebuilding), nameof(RebuildStateText), nameof(RebuildProgressText), nameof(RebuildPercent), nameof(CanCancelRebuild))]
  [NotifyCanExecuteChangedFor(nameof(OpenRebuildDialogCommand), nameof(AskCancelRebuildCommand), nameof(AskApplySettingsCommand))]
  public partial SearchIndexReport? Report { get; private set; }

  /// <summary>The cluster as last read, or <c>null</c> when OpenSearch didn't answer.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasCluster), nameof(ClusterText), nameof(ReplicaHint))]
  public partial SearchClusterReport? Cluster { get; private set; }

  /// <summary><c>true</c> once the index was read.</summary>
  public bool HasReport => Report is not null;

  /// <summary><c>true</c> once the cluster was read.</summary>
  public bool HasCluster => Cluster is not null;

  /// <summary>"scrinium → scrinium-2026…", or "No index yet".</summary>
  public string IndexText => Report is null ? string.Empty : Report.Index is null ? Report.Alias + " → no index yet" : Report.Alias + " → " + Report.Index;

  /// <summary>"Created 23 Dec 14:02", or empty.</summary>
  public string CreatedText => Report?.CreatedAt is { } created ? "Created " + SearchIndexText.When(created, _timeProvider.LocalTimeZone) : string.Empty;

  /// <summary>"1,204 pages of 1,204 in the database".</summary>
  public string SheetsText => Report is null ? string.Empty : SearchIndexText.Count(Report.IndexedSheets, Report.StoredSheets, "pages");

  /// <summary>"310 documents of 310 in the database".</summary>
  public string BundlesText => Report is null ? string.Empty : SearchIndexText.Count(Report.IndexedBundles, Report.StoredBundles, "documents");

  /// <summary>The index's size.</summary>
  public string SizeText => Report is null ? string.Empty : HealthText.Size(Report.SizeBytes);

  /// <summary>"2 shards (changes with a rebuild)".</summary>
  public string ShardsText => Report is null ? string.Empty : string.Format(CultureInfo.InvariantCulture, "{0} shard{1} (changes with a rebuild)", Report.Shards, Report.Shards == 1 ? string.Empty : "s");

  /// <summary>"Up to date", "Rebuild needed" or "Not checked yet".</summary>
  public string MappingText => Report is null ? string.Empty : SearchIndexText.Mapping(Report.Mapping);

  /// <summary><c>true</c> when the index needs a rebuild.</summary>
  public bool IsMappingOutOfDate => Report?.Mapping == "out-of-date";

  /// <summary>Why it needs a rebuild, or <c>null</c>.</summary>
  public string? MappingProblem => IsMappingOutOfDate ? Report?.MappingProblem : null;

  /// <summary>"green · 1 data node", or empty.</summary>
  public string ClusterText => Cluster is null ? string.Empty : string.Format(CultureInfo.InvariantCulture, "{0} · {1} data node{2}", Cluster.Health, Cluster.DataNodes, Cluster.DataNodes == 1 ? string.Empty : "s");

  /// <summary>The cluster's nodes: name, roles, heap and disk.</summary>
  public ObservableCollection<InfoRow> Nodes { get; } = [];

  /// <summary>The shards, one line each.</summary>
  public ObservableCollection<string> Shards { get; } = [];

  /// <summary>The last rebuilds, newest first.</summary>
  public ObservableCollection<RebuildRowItem> RecentRebuilds { get; } = [];

  /// <summary>The rebuild waiting or running, or <c>null</c>.</summary>
  public SearchIndexRebuild? ActiveRebuild => Report?.ActiveRebuild;

  /// <summary><c>true</c> while a rebuild waits or runs.</summary>
  public bool IsRebuilding => ActiveRebuild is not null;

  /// <summary>What the rebuild does now.</summary>
  public string RebuildStateText => ActiveRebuild is { } r ? SearchIndexText.State(r.State) + (r.CancelRequested ? " (cancelling)" : string.Empty) : string.Empty;

  /// <summary>"1,000 of 1,204 pages · 120 pages/s".</summary>
  public string RebuildProgressText => ActiveRebuild is { } r ? SearchIndexText.Progress(r) : string.Empty;

  /// <summary>The progress bar's value, 0 to 100.</summary>
  public double RebuildPercent => ActiveRebuild is { } r ? SearchIndexText.Percent(r) : 0;

  /// <summary><c>true</c> when the caller has <c>system.maintain</c> (set by the shell).</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ActionToolTip), nameof(CanCancelRebuild))]
  [NotifyCanExecuteChangedFor(nameof(OpenRebuildDialogCommand), nameof(AskCancelRebuildCommand), nameof(AskApplySettingsCommand))]
  public partial bool CanMaintain { get; set; }

  /// <summary>The actions' tooltip without <c>system.maintain</c>, or <c>null</c>.</summary>
  public string? ActionToolTip => CanMaintain ? null : HealthText.NeedsMaintain;

  /// <summary><c>true</c> when the running rebuild can be cancelled.</summary>
  public bool CanCancelRebuild => CanMaintain && ActiveRebuild is { CancelRequested: false };

  /// <summary>The replicas typed in the settings.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(ReplicaHint))]
  public partial int EditReplicas { get; set; }

  partial void OnEditReplicasChanged(int value) => _settingsEdited = true;

  /// <summary>The refresh interval typed in the settings.</summary>
  [ObservableProperty]
  public partial string EditRefreshInterval { get; set; } = string.Empty;

  partial void OnEditRefreshIntervalChanged(string value) => _settingsEdited = true;

  /// <summary>The hint when the typed replicas can't all be placed, or <c>null</c>.</summary>
  public string? ReplicaHint => Cluster is null ? null : SearchIndexText.ReplicaHint(EditReplicas, Cluster.DataNodes);

  /// <summary><c>true</c> while the settings change waits for confirmation.</summary>
  [ObservableProperty]
  public partial bool IsConfirmingApply { get; private set; }

  /// <summary>What the last settings change did, or why it failed; <c>null</c> before one.</summary>
  [ObservableProperty]
  public partial string? SettingsResult { get; private set; }

  /// <summary><c>true</c> while the rebuild dialog is open.</summary>
  [ObservableProperty]
  public partial bool IsRebuildDialogOpen { get; private set; }

  /// <summary>The new index's primary shards (the dialog; the live index's by default).</summary>
  [ObservableProperty]
  public partial int RebuildShards { get; set; }

  /// <summary>The new index's replicas (the dialog; the live index's by default).</summary>
  [ObservableProperty]
  public partial int RebuildReplicas { get; set; }

  /// <summary>"It writes 310 documents with 1,204 pages."</summary>
  public string RebuildWillWriteText => Report is null ? string.Empty : SearchIndexText.WillWrite(Report.StoredBundles, Report.StoredSheets);

  /// <summary><c>true</c> while cancelling the rebuild waits for confirmation.</summary>
  [ObservableProperty]
  public partial bool IsConfirmingCancel { get; private set; }

  /// <summary>Why the last action or refresh failed, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError))]
  public partial string? Error { get; private set; }

  /// <summary><c>true</c> when <see cref="Error"/> is set.</summary>
  public bool HasError => Error is not null;

  /// <summary><c>true</c> while the page is shown (set by the shell); starts and stops the refreshing.</summary>
  [ObservableProperty]
  public partial bool IsShown { get; set; }

  partial void OnIsShownChanged(bool value)
  {
    CancelPolling();
    if (value)
    {
      _polling = new CancellationTokenSource();

      // Not awaited: it runs until hidden. Never faults.
      _ = PollAsync(_polling.Token);
    }
  }

  /// <summary>Reads the index and the cluster. Never throws for an API problem.</summary>
  public async Task RefreshAsync(CancellationToken ct = default)
  {
    try
    {
      SearchIndexReport report = await _apiClient.GetSearchIndexAsync(ct);
      Report = report;
      OnPropertyChanged(nameof(RebuildWillWriteText));
      Replace(RecentRebuilds, report.RecentRebuilds.Select(r => SearchIndexText.Row(r, _timeProvider.LocalTimeZone)));
      if (!_settingsEdited)
      {
        EditReplicas = report.Replicas;
        EditRefreshInterval = report.RefreshInterval;
        _settingsEdited = false;
      }

      Error = null;
    }
    catch (ScriniumApiException ex)
    {
      Error = ex.Message;
    }

    try
    {
      SearchClusterReport cluster = await _apiClient.GetSearchClusterAsync(ct);
      Cluster = cluster;
      Replace(
        Nodes,
        cluster.Nodes.Select(n => new InfoRow(
          n.Name,
          string.Join(", ", n.Roles),
          string.Format(CultureInfo.InvariantCulture, "heap {0}% · disk {1}", n.HeapUsedPercent, SearchIndexText.Disk(n)))));
      Replace(Shards, cluster.Shards.OrderBy(s => s.Index, StringComparer.Ordinal).ThenBy(s => s.Shard).ThenBy(s => !s.Primary).Select(SearchIndexText.Shard));
    }
    catch (ScriniumApiException)
    {
      Cluster = null;
      Nodes.Clear();
      Shards.Clear();
    }
  }

  /// <summary>Stops refreshing and forgets everything (sign-out).</summary>
  public void Clear()
  {
    IsShown = false;
    Report = null;
    Cluster = null;
    Nodes.Clear();
    Shards.Clear();
    RecentRebuilds.Clear();
    IsRebuildDialogOpen = false;
    IsConfirmingCancel = false;
    IsConfirmingApply = false;
    SettingsResult = null;
    Error = null;
    _settingsEdited = false;
  }

  /// <summary>Stops refreshing.</summary>
  public void Dispose() => CancelPolling();

  private bool CanStartRebuild() => CanMaintain && Report is { Index: not null, ActiveRebuild: null };

  private bool CanAskCancel() => CanCancelRebuild;

  private bool CanApply() => CanMaintain && Report is { Index: not null };

  /// <summary>Opens the rebuild dialog with the live index's shards and replicas.</summary>
  [RelayCommand(CanExecute = nameof(CanStartRebuild))]
  private void OpenRebuildDialog()
  {
    if (Report is not { } report)
    {
      return;
    }

    RebuildShards = report.Shards;
    RebuildReplicas = report.Replicas;
    IsRebuildDialogOpen = true;
  }

  /// <summary>Closes the rebuild dialog without starting.</summary>
  [RelayCommand]
  private void CloseRebuildDialog() => IsRebuildDialogOpen = false;

  /// <summary>Starts the rebuild the dialog describes.</summary>
  [RelayCommand]
  private async Task StartRebuildAsync(CancellationToken ct)
  {
    if (!CanMaintain || RebuildShards < 1 || RebuildReplicas < 0)
    {
      return;
    }

    try
    {
      await _apiClient.StartSearchIndexRebuildAsync(RebuildShards, RebuildReplicas, ct);
      IsRebuildDialogOpen = false;
      Error = null;
    }
    catch (ScriniumApiException ex)
    {
      Error = ex.Message;
    }

    await RefreshAsync(ct);
  }

  /// <summary>Asks to cancel the running rebuild; <see cref="ConfirmCancelRebuildCommand"/> does it.</summary>
  [RelayCommand(CanExecute = nameof(CanAskCancel))]
  private void AskCancelRebuild() => IsConfirmingCancel = true;

  /// <summary>Cancels the running rebuild.</summary>
  [RelayCommand]
  private async Task ConfirmCancelRebuildAsync(CancellationToken ct)
  {
    IsConfirmingCancel = false;
    if (!CanMaintain || ActiveRebuild is not { } rebuild)
    {
      return;
    }

    try
    {
      await _apiClient.CancelSearchIndexRebuildAsync(rebuild.Id, ct);
      Error = null;
    }
    catch (ScriniumApiException ex)
    {
      Error = ex.Message;
    }

    await RefreshAsync(ct);
  }

  /// <summary>Keeps the rebuild running.</summary>
  [RelayCommand]
  private void KeepRebuild() => IsConfirmingCancel = false;

  /// <summary>Asks to apply the typed settings; <see cref="ConfirmApplySettingsCommand"/> does it.</summary>
  [RelayCommand(CanExecute = nameof(CanApply))]
  private void AskApplySettings()
  {
    SettingsResult = null;
    IsConfirmingApply = true;
  }

  /// <summary>Applies the typed replicas and refresh interval to the live index.</summary>
  [RelayCommand]
  private async Task ConfirmApplySettingsAsync(CancellationToken ct)
  {
    IsConfirmingApply = false;
    if (!CanMaintain)
    {
      return;
    }

    try
    {
      SearchIndexSettingsResult result = await _apiClient.ChangeSearchIndexSettingsAsync(EditReplicas, EditRefreshInterval.Trim(), ct);
      SettingsResult = result.Warning ?? string.Format(CultureInfo.InvariantCulture, "Applied: {0} replica{1}, refresh every {2}.", result.Replicas, result.Replicas == 1 ? string.Empty : "s", result.RefreshInterval);
      _settingsEdited = false;
    }
    catch (ScriniumApiException ex)
    {
      SettingsResult = ex.Message;
    }

    await RefreshAsync(ct);
  }

  /// <summary>Drops the settings change waiting for confirmation.</summary>
  [RelayCommand]
  private void CancelApplySettings() => IsConfirmingApply = false;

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
        await RefreshAsync(ct);
        await Task.Delay(PollInterval, _timeProvider, ct);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Hidden.
    }
  }
}