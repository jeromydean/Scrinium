using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;
using Scrinium.Client.Inspecting;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The inspector of one document (UI-14): its facts and file metadata (Details), the current page's text
/// and barcodes (Text) and who can see it (Access: a summary, and for people with Manage the list, SEC-1). The facts and
/// metadata are loaded once per document
/// (again after a failure); the page text follows the shown page while the Text tab is open, and an answer
/// for a page no longer shown is dropped.
/// </summary>
public sealed partial class InspectorViewModel : ObservableObject, IDisposable
{
  /// <summary>The title until the facts arrive.</summary>
  public const string PendingTitle = "Details";

  /// <summary>How long the Copy button says "Copied".</summary>
  public static readonly TimeSpan CopiedDuration = TimeSpan.FromSeconds(2);

  private readonly IScriniumApiClient _apiClient;
  private readonly TimeZoneInfo _zone;
  private readonly TimeProvider _timeProvider;
  private readonly CancellationTokenSource _cancellation = new();
  private List<FileMetadataRow> _fileMetadata = [];
  private bool _isMetadataCut;
  private CancellationTokenSource? _copiedTimer;
  private Task? _loading;
  private bool _loaded;
  private bool _disposed;

  // Bumped by every page text request; an older answer is dropped.
  private int _textGeneration;

  // The page whose text is shown or on its way; null for none.
  private Guid? _textSheet;

  /// <param name="apiClient">The API client.</param>
  /// <param name="bundleId">The bundle the inspector describes.</param>
  /// <param name="zone">The time zone dates are shown in; the machine's when <c>null</c>.</param>
  /// <param name="timeProvider">The clock of "Copied" and of the properties' "Saved · Undo" notice; the system's when <c>null</c>.</param>
  /// <exception cref="ArgumentNullException"><paramref name="apiClient"/> is null.</exception>
  public InspectorViewModel(IScriniumApiClient apiClient, Guid bundleId, TimeZoneInfo? zone = null, TimeProvider? timeProvider = null)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    _apiClient = apiClient;
    BundleId = bundleId;
    _zone = zone ?? TimeZoneInfo.Local;
    _timeProvider = timeProvider ?? TimeProvider.System;
    AccessList = new AccessListViewModel(apiClient, bundleId);
    Properties = new DocumentPropertiesViewModel(apiClient, bundleId, _timeProvider, _zone);

    // The properties live as long as the inspector, so the handler needs no unsubscribing.
    Properties.TitleChanged += (_, _) => OnPropertiesTitleChanged();
    Properties.AccessChanged += (_, _) => OnAccessChangedByTag();
    // The list lives as long as the inspector, so the handler needs no unsubscribing.
    AccessList.PropertyChanged += (_, e) =>
    {
      if (e.PropertyName == nameof(AccessListViewModel.Summary) && AccessList.Summary is { } summary)
      {
        AccessSentence = InspectorFormat.AccessSentence(summary);
      }
    };
  }

  /// <summary>Raised when a tag, the document type, an author or the uploader was clicked: Search should filter by it (UI-46).</summary>
  public event EventHandler<FilterLink>? FilterRequested;

  /// <summary>A value that filters the search was clicked.</summary>
  [RelayCommand]
  private void FilterBy(FilterLink? link)
  {
    if (link is not null)
    {
      FilterRequested?.Invoke(this, link);
    }
  }

  /// <summary>The title, type and tags (POC-5), editable with Write.</summary>
  public DocumentPropertiesViewModel Properties { get; }

  /// <summary>The access list; shown and loaded only when <see cref="CanManageAccess"/>.</summary>
  public AccessListViewModel AccessList { get; }

  /// <summary><c>true</c> when the user may see and change who has access (from the facts).</summary>
  [ObservableProperty]
  public partial bool CanManageAccess { get; private set; }

  /// <summary>The bundle the inspector describes.</summary>
  public Guid BundleId { get; }

  /// <summary>The facts as the API gave them, or <c>null</c> before they arrive.</summary>
  [ObservableProperty]
  public partial BundleDetails? Details { get; private set; }

  /// <summary>The display title ("Lease agreement", or "Document 10423 · Invoice.pdf"); <see cref="PendingTitle"/> before the facts arrive.</summary>
  [ObservableProperty]
  public partial string Title { get; private set; } = PendingTitle;

  /// <summary>The header's status line, e.g. "Text: 10 sheets text layer, 2 OCR"; empty before the facts arrive.</summary>
  [ObservableProperty]
  public partial string StatusLine { get; private set; } = string.Empty;

  /// <summary><c>true</c> while the facts or metadata load.</summary>
  [ObservableProperty]
  public partial bool IsLoading { get; private set; }

  /// <summary>Why the facts or metadata couldn't be loaded, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError))]
  public partial string? Error { get; private set; }

  /// <summary><c>true</c> when <see cref="Error"/> is set.</summary>
  public bool HasError => Error is not null;

  /// <summary>The Document section: number, files, pages, uploaded, text source.</summary>
  public ObservableCollection<InspectorRow> DocumentRows { get; } = [];

  /// <summary>The File metadata rows shown: the first <see cref="InspectorFormat.MetadataRowsShown"/>; the file metadata window has them all.</summary>
  public ObservableCollection<InspectorRow> MetadataRows { get; } = [];

  /// <summary>How many metadata keys the files have in all.</summary>
  public int MetadataKeyCount => _fileMetadata.Count;

  /// <summary><c>true</c> when the files have metadata.</summary>
  public bool HasMetadata => _fileMetadata.Count > 0;

  /// <summary>"No file metadata" when the facts arrived and the files have none.</summary>
  public bool HasNoMetadata => _loaded && _fileMetadata.Count == 0;

  /// <summary>The link that opens the file metadata window: "Show all 14 keys", or "Open file metadata" when the panel has them all.</summary>
  public string MetadataLinkText => InspectorFormat.MetadataLinkText(_fileMetadata.Count, allShown: !_isMetadataCut);

  /// <summary>The Access tab's sentence, e.g. "Shared with 1 person and 2 groups"; empty before the facts arrive.</summary>
  [ObservableProperty]
  public partial string AccessSentence { get; private set; } = string.Empty;

  /// <summary>The selected tab; Details at first.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsDetailsTabSelected), nameof(IsTextTabSelected), nameof(IsAccessTabSelected))]
  public partial InspectorTab SelectedTab { get; private set; }

  /// <summary><c>true</c> while the Details tab is selected.</summary>
  public bool IsDetailsTabSelected => SelectedTab == InspectorTab.Details;

  /// <summary><c>true</c> while the Text tab is selected.</summary>
  public bool IsTextTabSelected => SelectedTab == InspectorTab.Text;

  /// <summary><c>true</c> while the Access tab is selected.</summary>
  public bool IsAccessTabSelected => SelectedTab == InspectorTab.Access;

  /// <summary><c>true</c> while the inspector is shown; the page text is only fetched then (set by the document).</summary>
  [ObservableProperty]
  public partial bool IsActive { get; set; }

  /// <summary>The shown page's sheet (set by the document); <c>null</c> before a page is shown.</summary>
  public Guid? CurrentSheetId { get; private set; }

  /// <summary>The current page's text; empty while none is loaded.</summary>
  [ObservableProperty]
  public partial string PageText { get; private set; } = string.Empty;

  /// <summary>The barcodes on the current page (ING-8), in order; empty while none are loaded.</summary>
  public ObservableCollection<PageBarcodeItem> PageBarcodes { get; } = [];

  /// <summary><c>true</c> when the current page has barcodes.</summary>
  [ObservableProperty]
  public partial bool HasPageBarcodes { get; private set; }

  /// <summary>Where the current page's text came from ("From OCR"); empty while none is loaded.</summary>
  [ObservableProperty]
  public partial string PageTextSource { get; private set; } = string.Empty;

  /// <summary><c>true</c> when the current page's text is loaded and not empty (enables Copy).</summary>
  [ObservableProperty]
  public partial bool HasPageText { get; private set; }

  /// <summary><c>true</c> for <see cref="CopiedDuration"/> after the current page's text was copied (UI-37).</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(CopyText), nameof(CopyAccessibleName))]
  public partial bool IsPageTextCopied { get; private set; }

  /// <summary>The copy button's text.</summary>
  public string CopyText => IsPageTextCopied ? "Copied" : "Copy";

  /// <summary>The copy button's name for screen readers.</summary>
  public string CopyAccessibleName => IsPageTextCopied ? "Sheet text copied" : "Copy the sheet's text";

  /// <summary>The "Copied" timer; for tests.</summary>
  public Task CopiedExpiry { get; private set; } = Task.CompletedTask;

  /// <summary><c>true</c> when the current page's text is loaded and empty: "This sheet has no text."</summary>
  [ObservableProperty]
  public partial bool IsPageTextEmpty { get; private set; }

  /// <summary><c>true</c> while the current page's text loads.</summary>
  [ObservableProperty]
  public partial bool IsPageTextLoading { get; private set; }

  /// <summary>Why the current page's text couldn't be loaded, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasPageTextError))]
  public partial string? PageTextError { get; private set; }

  /// <summary><c>true</c> when <see cref="PageTextError"/> is set.</summary>
  public bool HasPageTextError => PageTextError is not null;

  /// <summary>
  /// Loads the facts and the file metadata, once: a call while they load waits for that load, and a call
  /// after a failure tries again.
  /// </summary>
  public Task LoadAsync()
  {
    if (_disposed || _loaded)
    {
      return Task.CompletedTask;
    }

    if (_loading is { IsCompleted: false } running)
    {
      return running;
    }

    _loading = LoadCoreAsync();
    return _loading;
  }

  /// <summary>
  /// The document shows another page: the Text tab follows it. The text is fetched now when the inspector
  /// is shown with the Text tab selected, otherwise when that happens.
  /// </summary>
  public Task ShowPageAsync(Guid sheetId)
  {
    if (CurrentSheetId != sheetId)
    {
      EndCopied();
    }

    CurrentSheetId = sheetId;
    return RefreshPageTextAsync();
  }

  /// <summary>
  /// The page's text is on the clipboard: says "Copied" for <see cref="CopiedDuration"/>, from now on when it
  /// already says so. Does nothing when another page is shown by now, or after <see cref="Dispose"/>.
  /// </summary>
  /// <param name="sheetId">The page whose text was copied.</param>
  public void MarkPageTextCopied(Guid? sheetId)
  {
    if (_disposed || sheetId is null || sheetId != CurrentSheetId)
    {
      return;
    }

    EndCopiedTimer();
    _copiedTimer = new CancellationTokenSource();
    IsPageTextCopied = true;
    CopiedExpiry = EndCopiedLaterAsync(_copiedTimer.Token);
  }

  /// <summary>Selects a tab; the Text tab fetches the current page's text.</summary>
  [RelayCommand]
  private Task SelectTabAsync(InspectorTab tab)
  {
    SelectedTab = tab;
    return Task.WhenAll(RefreshPageTextAsync(), RefreshAccessListAsync());
  }

  /// <summary>Returns the file metadata window's view model (UI-42), or <c>null</c> while there is no metadata.</summary>
  public FileMetadataViewModel? CreateFileMetadata() =>
    HasMetadata ? new FileMetadataViewModel(BundleId, Title, _fileMetadata) : null;

  /// <summary>Stops every load; answers that still arrive are dropped.</summary>
  public void Dispose()
  {
    if (_disposed)
    {
      return;
    }

    _disposed = true;
    _textGeneration++;
    EndCopied();
    Properties.Dispose();
    _cancellation.Cancel();
    _cancellation.Dispose();
  }

  private async Task EndCopiedLaterAsync(CancellationToken ct)
  {
    try
    {
      await Task.Delay(CopiedDuration, _timeProvider, ct);
      EndCopied();
    }
    catch (OperationCanceledException)
    {
      // Copied again, another page or closed.
    }
  }

  private void EndCopied()
  {
    EndCopiedTimer();
    IsPageTextCopied = false;
  }

  private void EndCopiedTimer()
  {
    _copiedTimer?.Cancel();
    _copiedTimer?.Dispose();
    _copiedTimer = null;
  }

  partial void OnIsActiveChanged(bool value)
  {
    if (value)
    {
      _ = LoadAsync();
      _ = RefreshPageTextAsync();
      RefreshProperties();
    }
  }

  /// <summary>
  /// The document was activated or the inspector shown: once the facts are in, reloads the title, type and tags
  /// (nothing polls, POC-5). Doesn't wait for the answer.
  /// </summary>
  public void RefreshProperties()
  {
    if (_loaded && !_disposed)
    {
      _ = Properties.ReloadAsync();
    }
  }

  // A saved or reloaded title: the header and, through Details, the tab follow.
  private void OnPropertiesTitleChanged()
  {
    if (Details is not BundleDetails details || details.Title == Properties.StoredTitle)
    {
      return;
    }

    Details = details with { Title = Properties.StoredTitle, DisplayTitle = Properties.DisplayTitle };
    Title = Properties.DisplayTitle;
  }

  private async Task LoadCoreAsync()
  {
    CancellationToken ct = _cancellation.Token;
    Error = null;
    IsLoading = true;
    try
    {
      Task<BundleDetails> details = _apiClient.GetBundleDetailsAsync(BundleId, ct);
      Task<BundleMetadata> metadata = _apiClient.GetBundleMetadataAsync(BundleId, ct);
      await Task.WhenAll(details, metadata);
      if (_disposed)
      {
        return;
      }

      Show(await details, await metadata);
    }
    catch (ScriniumApiException ex) when (!_disposed)
    {
      Error = ex.Message;
    }
    catch (ScriniumApiException)
    {
      // Closed; the error doesn't matter.
    }
    catch (OperationCanceledException) when (_disposed)
    {
      // Closed.
    }
    finally
    {
      if (!_disposed)
      {
        IsLoading = false;
      }
    }
  }

  private void Show(BundleDetails? details, BundleMetadata? metadata)
  {
    // A mocked client without answers gives null; the inspector then stays empty.
    if (details is null)
    {
      return;
    }

    Details = details;
    Title = details.DisplayTitle;
    Properties.Load(details);

    // "+ Add" is enabled, or disabled with the reason, once the answer comes; people with Read only may be
    // offered an Access tag delegated to them (POC-5b). Never faults.
    _ = Properties.RefreshAddableTagsAsync();
    StatusLine = InspectorFormat.StatusLine(details.Text);
    AccessSentence = InspectorFormat.AccessSentence(details.Access);
    CanManageAccess = details.CanManageAccess;
    _ = RefreshAccessListAsync();

    DocumentRows.Clear();
    DocumentRows.Add(new InspectorRow("Number", details.DocumentNumber.ToString(CultureInfo.InvariantCulture)));
    foreach (BundleFile file in details.Files)
    {
      DocumentRows.Add(new InspectorRow(details.Files.Count == 1 ? "File" : "Files", InspectorFormat.FileLine(file)));
    }

    DocumentRows.Add(new InspectorRow("Sheets", details.PageCount.ToString(CultureInfo.InvariantCulture)));
    DocumentRows.Add(InspectorRow.Of("Uploaded", InspectorFormat.Uploaded(details, _zone)));
    DocumentRows.Add(new InspectorRow("Text source", InspectorFormat.TextSources(details.Text)));

    IReadOnlyList<FileMetadata> files = metadata?.Files ?? [];
    _fileMetadata = files.SelectMany(f => InspectorFormat.FileMetadataRows(f.FileName, f.Entries, _zone)).ToList();
    List<InspectorRow> rows = files.Count == 1
      ? InspectorFormat.MetadataRows(files[0].Entries, _zone).ToList()
      : files.SelectMany(f => PrefixRows(f, InspectorFormat.MetadataRows(f.Entries, _zone))).ToList();
    _isMetadataCut = rows.Count > InspectorFormat.MetadataRowsShown;
    MetadataRows.Clear();
    foreach (InspectorRow row in rows.Take(InspectorFormat.MetadataRowsShown))
    {
      MetadataRows.Add(row);
    }

    _loaded = true;
    RaiseMetadataChanged();
  }

  // With several files, each file's rows are headed by its name.
  private static IEnumerable<InspectorRow> PrefixRows(FileMetadata file, IReadOnlyList<InspectorRow> rows)
  {
    if (rows.Count == 0)
    {
      return [];
    }

    return rows.Prepend(new InspectorRow("File", file.FileName));
  }

  private void RaiseMetadataChanged()
  {
    OnPropertyChanged(nameof(MetadataKeyCount));
    OnPropertyChanged(nameof(HasMetadata));
    OnPropertyChanged(nameof(HasNoMetadata));
    OnPropertyChanged(nameof(MetadataLinkText));
  }

  // An Access tag added or removed in the properties changed the rows: a list already shown loads again.
  private void OnAccessChangedByTag()
  {
    if (!_disposed && CanManageAccess && AccessList.IsLoaded && !AccessList.IsBusy && !Properties.IsLocked)
    {
      _ = AccessList.LoadAsync();
    }
  }

  // The list is loaded the first time the Access tab shows for someone who may manage access.
  private Task RefreshAccessListAsync() =>
    _disposed || !CanManageAccess || SelectedTab != InspectorTab.Access || AccessList.IsLoaded || AccessList.IsBusy
      ? Task.CompletedTask
      : AccessList.LoadAsync();

  private void ShowBarcodes(IReadOnlyList<SheetBarcode> barcodes)
  {
    PageBarcodes.Clear();
    foreach (SheetBarcode barcode in barcodes)
    {
      PageBarcodes.Add(new PageBarcodeItem(InspectorFormat.BarcodeType(barcode.Type), barcode.Value, _timeProvider));
    }

    HasPageBarcodes = PageBarcodes.Count > 0;
  }

  private async Task RefreshPageTextAsync()
  {
    if (_disposed || !IsActive || SelectedTab != InspectorTab.Text || CurrentSheetId is not Guid sheetId || _textSheet == sheetId)
    {
      return;
    }

    int generation = ++_textGeneration;
    _textSheet = sheetId;
    PageTextError = null;
    PageText = string.Empty;
    PageTextSource = string.Empty;
    HasPageText = false;
    ShowBarcodes([]);
    IsPageTextEmpty = false;
    IsPageTextLoading = true;
    try
    {
      SheetText text = await _apiClient.GetSheetTextAsync(sheetId, _cancellation.Token);
      if (generation != _textGeneration)
      {
        return;
      }

      // A mocked client without an answer gives null; shown as not extracted.
      string? value = text?.Text;
      PageText = value ?? string.Empty;
      PageTextSource = InspectorFormat.TextSource(text?.Source);
      HasPageText = !string.IsNullOrEmpty(value);
      IsPageTextEmpty = value is not null && value.Length == 0;
      ShowBarcodes(text?.Barcodes ?? []);
    }
    catch (ScriniumApiException ex) when (generation == _textGeneration)
    {
      PageTextError = ex.Message;
      _textSheet = null;
    }
    catch (ScriniumApiException)
    {
      // Another page or closed.
    }
    catch (OperationCanceledException) when (generation != _textGeneration || _disposed)
    {
      // Closed.
    }
    finally
    {
      if (generation == _textGeneration)
      {
        IsPageTextLoading = false;
      }
    }
  }
}