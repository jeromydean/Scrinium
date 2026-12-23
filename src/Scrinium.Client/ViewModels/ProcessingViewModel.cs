using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Processing;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The Processing screen (UI-20): the uploads the user may see, newest first, in tabs with counts, each
/// with its stage chips and status; Retry for the user's own failed uploads; the selected upload's
/// timeline. While the screen is shown (<see cref="IsShown"/>) it refreshes every
/// <see cref="ActiveRefreshInterval"/> as long as something is in progress and every
/// <see cref="IdleRefreshInterval"/> otherwise; it refreshes at once when this app's upload is
/// accepted or finishes, shown or not, so the rail's badge stays current. Files still being sent
/// (no job yet) and files the API refused are shown above the list from <see cref="UploadViewModel"/>.
/// </summary>
public sealed partial class ProcessingViewModel : ObservableObject, IDisposable
{
  /// <summary>How often the list is refreshed while something is in progress.</summary>
  public static readonly TimeSpan ActiveRefreshInterval = TimeSpan.FromSeconds(2);

  /// <summary>How often the list is refreshed while nothing is in progress.</summary>
  public static readonly TimeSpan IdleRefreshInterval = TimeSpan.FromSeconds(15);

  /// <summary>How many uploads one page (and Load more) brings.</summary>
  public const int PageSize = 50;

  /// <summary>The most uploads one request may bring (the API's limit); a refresh brings at most this many.</summary>
  public const int MaxPageSize = 100;

  private readonly IScriniumApiClient _apiClient;
  private readonly IAuthenticationService _authentication;
  private readonly TimeProvider _timeProvider;
  private CancellationTokenSource? _polling;
  private int _listVersion;
  private int _detailsVersion;

  public ProcessingViewModel(IScriniumApiClient apiClient, IAuthenticationService authentication, UploadViewModel upload, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(authentication);
    ArgumentNullException.ThrowIfNull(upload);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _authentication = authentication;
    _timeProvider = timeProvider;
    Upload = upload;
    Timeline = new UploadTimelineViewModel(timeProvider.LocalTimeZone);
    Upload.Accepted += OnUploadChanged;
    Upload.Finished += OnUploadChanged;
    Upload.Uploads.CollectionChanged += OnLocalUploadsChanged;
    foreach (UploadItem item in Upload.Uploads)
    {
      item.PropertyChanged += OnLocalUploadChanged;
    }

    SyncLocalUploads();
  }

  /// <summary>Raised when the timeline's Open document is clicked; the shell opens the bundle.</summary>
  public event EventHandler<UploadEntry>? OpenRequested;

  /// <summary>This app's uploads (the drop zone and the files still being sent).</summary>
  public UploadViewModel Upload { get; }

  /// <summary>Files without a job yet: being sent, or refused by the API (with its reason).</summary>
  public ObservableCollection<UploadItem> LocalUploads { get; } = [];

  /// <summary><c>true</c> when <see cref="LocalUploads"/> has any.</summary>
  public bool HasLocalUploads => LocalUploads.Count > 0;

  /// <summary>The uploads of the current tab, newest first.</summary>
  public ObservableCollection<UploadRowViewModel> Rows { get; } = [];

  /// <summary>The selected upload's side panel.</summary>
  public UploadTimelineViewModel Timeline { get; }

  /// <summary>The current tab.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsAllSelected), nameof(IsInProgressSelected), nameof(IsFailedSelected), nameof(IsMineSelected))]
  public partial UploadListFilter Filter { get; private set; }

  /// <summary><c>true</c> when the All tab is selected.</summary>
  public bool IsAllSelected => Filter == UploadListFilter.All;

  /// <summary><c>true</c> when the In progress tab is selected.</summary>
  public bool IsInProgressSelected => Filter == UploadListFilter.InProgress;

  /// <summary><c>true</c> when the Failed tab is selected.</summary>
  public bool IsFailedSelected => Filter == UploadListFilter.Failed;

  /// <summary><c>true</c> when the Mine tab is selected.</summary>
  public bool IsMineSelected => Filter == UploadListFilter.Mine;

  /// <summary>How many uploads each tab holds, as last answered.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(AllTabText), nameof(InProgressTabText), nameof(FailedTabText), nameof(MineTabText), nameof(InProgressCount), nameof(HasInProgress))]
  public partial UploadCounts Counts { get; private set; } = new(0, 0, 0, 0);

  /// <summary>"All  214".</summary>
  public string AllTabText => UploadText.Tab(UploadListFilter.All, Counts.All);

  /// <summary>"In progress  7".</summary>
  public string InProgressTabText => UploadText.Tab(UploadListFilter.InProgress, Counts.InProgress);

  /// <summary>"Failed  2".</summary>
  public string FailedTabText => UploadText.Tab(UploadListFilter.Failed, Counts.Failed);

  /// <summary>"Mine  41".</summary>
  public string MineTabText => UploadText.Tab(UploadListFilter.Mine, Counts.Mine);

  /// <summary>Uploads in progress (the rail's badge).</summary>
  public int InProgressCount => Counts.InProgress;

  /// <summary><c>true</c> when any upload is in progress.</summary>
  public bool HasInProgress => Counts.InProgress > 0;

  /// <summary>The cursor of the next page, or <c>null</c> when the list is complete.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasMore))]
  public partial string? NextCursor { get; private set; }

  /// <summary><c>true</c> when Load more is offered.</summary>
  public bool HasMore => NextCursor is not null;

  /// <summary><c>true</c> until the first answer for the current tab.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsEmpty))]
  public partial bool IsLoading { get; private set; }

  /// <summary><c>true</c> when the tab has no upload (and nothing is being sent).</summary>
  public bool IsEmpty => !IsLoading && Rows.Count == 0 && LocalUploads.Count == 0 && LoadError is null;

  /// <summary>Why the list could not be loaded, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasLoadError), nameof(IsEmpty))]
  public partial string? LoadError { get; private set; }

  /// <summary><c>true</c> when <see cref="LoadError"/> is set.</summary>
  public bool HasLoadError => LoadError is not null;

  /// <summary>The selected upload, whose timeline the side panel shows.</summary>
  [ObservableProperty]
  public partial UploadRowViewModel? SelectedRow { get; set; }

  /// <summary><c>true</c> while the screen is shown and someone is signed in (set by the shell); starts and stops the refreshing.</summary>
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

  partial void OnSelectedRowChanged(UploadRowViewModel? value)
  {
    Timeline.Clear();
    if (value is not null)
    {
      Timeline.Given = value.Given;
      // Not awaited: the panel shows its own error.
      _ = RefreshDetailsAsync(value.JobId, CancellationToken.None);
    }
  }

  /// <summary>Reloads the current tab from its start (as many uploads as are shown, up to <see cref="MaxPageSize"/>) and the selected upload's timeline. Never throws for an API problem.</summary>
  public async Task RefreshAsync(CancellationToken ct = default)
  {
    if (!_authentication.IsSignedIn)
    {
      return;
    }

    int version = ++_listVersion;
    UploadListFilter filter = Filter;
    int limit = Math.Clamp(Rows.Count, PageSize, MaxPageSize);
    try
    {
      UploadList list = await _apiClient.ListUploadsAsync(filter, null, limit, ct);
      if (version != _listVersion)
      {
        return;
      }

      Counts = list.Counts;
      NextCursor = list.NextCursor;
      ShowRows(list.Items);
      LoadError = null;
    }
    catch (ScriniumApiException ex)
    {
      if (version == _listVersion)
      {
        LoadError = ex.Message;
      }
    }
    finally
    {
      if (version == _listVersion)
      {
        IsLoading = false;
        OnPropertyChanged(nameof(IsEmpty));
      }
    }

    if (SelectedRow is { } selected)
    {
      await RefreshDetailsAsync(selected.JobId, ct);
    }
  }

  /// <summary>Stops refreshing and forgets the list (sign-out).</summary>
  public void Clear()
  {
    IsShown = false;
    _listVersion++;
    _detailsVersion++;
    SelectedRow = null;
    Rows.Clear();
    Counts = new UploadCounts(0, 0, 0, 0);
    NextCursor = null;
    LoadError = null;
    OnPropertyChanged(nameof(IsEmpty));
  }

  /// <summary>Stops refreshing.</summary>
  public void Dispose()
  {
    CancelPolling();
    Upload.Accepted -= OnUploadChanged;
    Upload.Finished -= OnUploadChanged;
    Upload.Uploads.CollectionChanged -= OnLocalUploadsChanged;
    foreach (UploadItem item in Upload.Uploads)
    {
      item.PropertyChanged -= OnLocalUploadChanged;
    }
  }

  /// <summary>Shows another tab, from its start.</summary>
  [RelayCommand]
  private async Task SelectFilterAsync(UploadListFilter filter)
  {
    if (filter == Filter && Rows.Count > 0)
    {
      return;
    }

    Filter = filter;
    SelectedRow = null;
    Rows.Clear();
    NextCursor = null;
    IsLoading = true;
    await RefreshAsync();
  }

  /// <summary>Appends the next page.</summary>
  [RelayCommand]
  private async Task LoadMoreAsync()
  {
    if (NextCursor is not { } cursor || !_authentication.IsSignedIn)
    {
      return;
    }

    int version = ++_listVersion;
    try
    {
      UploadList list = await _apiClient.ListUploadsAsync(Filter, cursor, PageSize);
      if (version != _listVersion)
      {
        return;
      }

      Counts = list.Counts;
      NextCursor = list.NextCursor;
      foreach (UploadEntry entry in list.Items)
      {
        if (Rows.FirstOrDefault(r => r.JobId == entry.JobId) is { } row)
        {
          row.Update(entry);
        }
        else
        {
          Rows.Add(new UploadRowViewModel(entry) { Given = Upload.GivenFor(entry.JobId) });
        }
      }

      LoadError = null;
    }
    catch (ScriniumApiException ex)
    {
      if (version == _listVersion)
      {
        LoadError = ex.Message;
      }
    }
  }

  /// <summary>Retries a failed upload of the user's, then refreshes. A refusal is shown on the row.</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private async Task RetryAsync(UploadRowViewModel? row)
  {
    if (row is null || !row.CanRetry)
    {
      return;
    }

    row.IsRetrying = true;
    row.RetryError = null;
    try
    {
      row.Update(await _apiClient.RetryUploadAsync(row.JobId));
    }
    catch (ScriniumApiException ex)
    {
      row.RetryError = ex.Message;
    }
    finally
    {
      row.IsRetrying = false;
    }

    await RefreshAsync();
  }

  /// <summary>Opens the selected upload's document (the timeline's Open document).</summary>
  [RelayCommand]
  private void OpenSelected()
  {
    if (Timeline is { CanOpen: true, Details: { } details })
    {
      OpenRequested?.Invoke(this, details.Upload);
    }
  }

  private async Task RefreshDetailsAsync(Guid jobId, CancellationToken ct)
  {
    int version = ++_detailsVersion;
    try
    {
      UploadDetails details = await _apiClient.GetUploadAsync(jobId, ct);
      if (version == _detailsVersion && SelectedRow?.JobId == jobId)
      {
        Timeline.Show(details);
      }
    }
    catch (ScriniumApiException ex)
    {
      if (version == _detailsVersion && SelectedRow?.JobId == jobId)
      {
        Timeline.ShowError(ex.Message);
      }
    }
  }

  // Keeps the rows that are still listed (so selection and scroll stay), in the API's order.
  private void ShowRows(IReadOnlyList<UploadEntry> entries)
  {
    Dictionary<Guid, UploadRowViewModel> existing = Rows.ToDictionary(r => r.JobId);
    List<UploadRowViewModel> next = new(entries.Count);
    foreach (UploadEntry entry in entries)
    {
      if (existing.TryGetValue(entry.JobId, out UploadRowViewModel? row))
      {
        row.Update(entry);

        // Listed by a refresh that ran while the file was still being sent: what it was given is known now.
        row.Given ??= Upload.GivenFor(entry.JobId);
        if (ReferenceEquals(row, SelectedRow))
        {
          Timeline.Given ??= row.Given;
        }
      }
      else
      {
        row = new UploadRowViewModel(entry) { Given = Upload.GivenFor(entry.JobId) };
      }

      next.Add(row);
    }

    HashSet<UploadRowViewModel> kept = next.ToHashSet();
    for (int i = Rows.Count - 1; i >= 0; i--)
    {
      if (!kept.Contains(Rows[i]))
      {
        Rows.RemoveAt(i);
      }
    }

    for (int i = 0; i < next.Count; i++)
    {
      if (i < Rows.Count && ReferenceEquals(Rows[i], next[i]))
      {
        continue;
      }

      int at = Rows.IndexOf(next[i]);
      if (at >= 0)
      {
        Rows.Move(at, i);
      }
      else
      {
        Rows.Insert(i, next[i]);
      }
    }

    if (SelectedRow is { } selected && !kept.Contains(selected))
    {
      SelectedRow = null;
    }
  }

  private TimeSpan NextInterval() =>
    Counts.InProgress > 0 || Rows.Any(r => r.IsProcessing) || LocalUploads.Any(u => u.IsActive) ? ActiveRefreshInterval : IdleRefreshInterval;

  private async Task PollAsync(CancellationToken ct)
  {
    try
    {
      if (Rows.Count == 0)
      {
        IsLoading = true;
      }

      while (!ct.IsCancellationRequested)
      {
        await RefreshAsync(ct);
        await Task.Delay(NextInterval(), _timeProvider, ct);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Hidden or signed out.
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

  // An upload of this app's was accepted or finished: the list and the badge change now.
  private void OnUploadChanged(object? sender, UploadItem item) => _ = RefreshAsync();

  private void OnLocalUploadsChanged(object? sender, NotifyCollectionChangedEventArgs e)
  {
    foreach (UploadItem item in e.OldItems?.OfType<UploadItem>() ?? [])
    {
      item.PropertyChanged -= OnLocalUploadChanged;
    }

    foreach (UploadItem item in e.NewItems?.OfType<UploadItem>() ?? [])
    {
      item.PropertyChanged += OnLocalUploadChanged;
    }

    SyncLocalUploads();
  }

  private void OnLocalUploadChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName is nameof(UploadItem.JobId) or nameof(UploadItem.State))
    {
      SyncLocalUploads();
    }
  }

  // The files without a job, in the upload list's order.
  private void SyncLocalUploads()
  {
    List<UploadItem> next = Upload.Uploads.Where(u => u.JobId is null && (u.IsActive || u.IsFailed)).ToList();
    if (next.SequenceEqual(LocalUploads))
    {
      return;
    }

    LocalUploads.Clear();
    foreach (UploadItem item in next)
    {
      LocalUploads.Add(item);
    }

    OnPropertyChanged(nameof(HasLocalUploads));
    OnPropertyChanged(nameof(IsEmpty));
  }
}