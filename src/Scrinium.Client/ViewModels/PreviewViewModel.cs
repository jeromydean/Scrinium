using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The search's preview pane: the selected result's page, with its title and facts, and flipping
/// through the bundle's pages; its Hits tab lists the bundle's matching pages (UI-18), its Details tab the
/// bundle's facts (UI-14) and its Similar tab the documents like it (SEARCH-19). Only the latest selection's
/// answers are shown.
/// </summary>
public sealed partial class PreviewViewModel : ObservableObject, IDisposable
{
  /// <summary>How many similar documents the Similar tab lists.</summary>
  public const int SimilarCount = 10;

  /// <summary>The Similar tab's note when no document is like the previewed one.</summary>
  public const string NoSimilarNote = "No similar documents. Documents are compared by their page text.";

  private readonly IScriniumApiClient _apiClient;
  private readonly TimeProvider _timeProvider;

  // The generation whose similar documents were asked for, or -1; asked once per previewed result.
  private int _similarGeneration = -1;

  // Bumped by every ShowAsync and Close; an answer for an older generation is dropped.
  private int _generation;

  // Bumped by every page change; a page answer for an older one is dropped.
  private int _pageGeneration;

  private CancellationTokenSource _cancellation = new();
  private IReadOnlyList<BundleSheet> _sheets = [];
  private int _index;

  /// <summary>Creates the preview.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="apiClient"/> is null.</exception>
  public PreviewViewModel(IScriniumApiClient apiClient)
    : this(apiClient, TimeProvider.System)
  {
  }

  /// <summary>Creates the preview; the Similar tab's upload days are taken in <paramref name="timeProvider"/>'s local zone.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public PreviewViewModel(IScriniumApiClient apiClient, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _timeProvider = timeProvider;
  }

  /// <summary>Raised when a tag chip in the Details tab was clicked: the search should filter by the tag (POC-5).</summary>
  public event EventHandler<Metadata.TagChipItem>? TagFilterRequested;

  /// <summary>Raised when a document type, author or uploader in the Details tab was clicked: the search should filter by it (UI-46).</summary>
  public event EventHandler<FilterLink>? FilterRequested;

  /// <summary>Raised when a change in the Details tab was saved (WORK-1): the result row and the filters follow.</summary>
  public event EventHandler<SavedProperties>? PropertiesSaved;

  /// <summary>Raised when a tag was created from the Details tab (POC-5): the app's tag lists should reload.</summary>
  public event EventHandler? TagCreated;

  /// <summary>
  /// Raised with the document's title when the user removed an Access tag in the preview's details and can no
  /// longer see the document (POC-5b); the status bar says so.
  /// </summary>
  public event EventHandler<string>? DocumentHandedOn;

  /// <summary>The previewed result, or <c>null</c> while the pane is closed.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsOpen), nameof(Title))]
  public partial SearchResultItem? Item { get; private set; }

  /// <summary><c>true</c> while a result is previewed.</summary>
  public bool IsOpen => Item is not null;

  /// <summary>The previewed result's title; empty while closed.</summary>
  public string Title => Item?.Title ?? string.Empty;

  /// <summary>"No. 10423 · PDF · Contract · Alex Morgan · Page 3 of 12"; parts not known yet are left out.</summary>
  public string Facts => DetailPart.TextOf(FactParts);

  /// <summary><see cref="Facts"/> in pieces: the document type and the author filter the search when clicked (UI-46).</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(Facts))]
  public partial IReadOnlyList<DetailPart> FactParts { get; private set; } = [];

  /// <summary>"Page 3 of 12", or empty while the page list loads.</summary>
  [ObservableProperty]
  public partial string PageLabel { get; private set; } = string.Empty;

  /// <summary>The current page's PDF; <c>null</c> while it loads or when it failed.</summary>
  [ObservableProperty]
  public partial byte[]? Pdf { get; private set; }

  /// <summary>The thumbnail shown in the page's place while the PDF loads, or <c>null</c>.</summary>
  [ObservableProperty]
  public partial byte[]? Placeholder { get; private set; }

  /// <summary><c>true</c> while the current page loads.</summary>
  [ObservableProperty]
  public partial bool IsLoading { get; private set; }

  /// <summary>Why the page or the page list could not be loaded, or <c>null</c>.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasError))]
  public partial string? Error { get; private set; }

  /// <summary><c>true</c> when <see cref="Error"/> is set.</summary>
  public bool HasError => Error is not null;

  /// <summary>The bundle of the previewed result, or <c>null</c> while closed.</summary>
  public Guid? BundleId => Item?.BundleId;

  /// <summary>The sheet shown now (the result's own until the user flips), or <c>null</c> while closed.</summary>
  public Guid? CurrentSheetId => Item is null ? null : _sheets.Count > 0 ? _sheets[_index].SheetId : Item.SheetId;

  /// <summary><c>true</c> while the Hits tab is shown instead of the page.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsPreviewTabSelected))]
  public partial bool IsHitsTabSelected { get; set; }

  /// <summary><c>true</c> while the Details tab (UI-14) is shown instead of the page.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsPreviewTabSelected))]
  public partial bool IsDetailsTabSelected { get; private set; }

  /// <summary><c>true</c> while the Similar tab (SEARCH-19) is shown instead of the page.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsPreviewTabSelected))]
  public partial bool IsSimilarTabSelected { get; private set; }

  /// <summary><c>true</c> while the page is shown (neither Hits, Details nor Similar).</summary>
  public bool IsPreviewTabSelected => !IsHitsTabSelected && !IsDetailsTabSelected && !IsSimilarTabSelected;

  /// <summary>The documents like the previewed one, best first, loaded when the Similar tab is first shown.</summary>
  public ObservableCollection<SearchResultItem> Similar { get; } = [];

  /// <summary><c>true</c> while the similar documents load.</summary>
  [ObservableProperty]
  public partial bool IsSimilarLoading { get; private set; }

  /// <summary>Why the similar documents could not be loaded, or <c>null</c>. Showing the tab again retries.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasSimilarError))]
  public partial string? SimilarError { get; private set; }

  /// <summary><c>true</c> when <see cref="SimilarError"/> is set.</summary>
  public bool HasSimilarError => SimilarError is not null;

  /// <summary><see cref="NoSimilarNote"/> when the answer listed nothing; empty otherwise.</summary>
  [ObservableProperty]
  public partial string SimilarNote { get; private set; } = string.Empty;

  /// <summary>The previewed bundle's facts and file metadata for the Details tab (UI-14), loaded when the tab is first shown; <c>null</c> while closed.</summary>
  [ObservableProperty]
  public partial InspectorViewModel? Details { get; private set; }

  /// <summary>The previewed bundle's matching pages that came with the search (thumbnail and "Page 7").</summary>
  public ObservableCollection<ThumbnailItem> Hits { get; } = [];

  /// <summary><c>true</c> when the Hits tab lists pages.</summary>
  public bool HasHits => Hits.Count > 0;

  /// <summary>"and 4 more pages match" under the list when more pages match than came with the search; empty otherwise.</summary>
  [ObservableProperty]
  public partial string HitsNote { get; private set; } = string.Empty;

  /// <summary><c>true</c> when a page before the current one exists.</summary>
  public bool CanGoPrevious => _sheets.Count > 0 && _index > 0;

  /// <summary><c>true</c> when a page after the current one exists.</summary>
  public bool CanGoNext => _index < _sheets.Count - 1;

  /// <summary>
  /// Previews a result: its own page first, and the bundle's page list for flipping. Anything still
  /// loading for the previous result is cancelled.
  /// </summary>
  /// <param name="item">The result.</param>
  /// <param name="placeholder">Its thumbnail, if already loaded; otherwise the row's image is used.</param>
  /// <returns>A task that completes when the page and the page list have loaded or failed.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
  public async Task ShowAsync(SearchResultItem item, byte[]? placeholder = null)
  {
    ArgumentNullException.ThrowIfNull(item);
    CancellationToken ct = Reset();
    int generation = _generation;
    Item = item;
    Details = new InspectorViewModel(_apiClient, item.BundleId);
    Details.Properties.TagFilterRequested += OnDetailsTagFilterRequested;
    Details.FilterRequested += (_, link) => FilterRequested?.Invoke(this, link);
    Details.Properties.TagCreated += (_, _) => TagCreated?.Invoke(this, EventArgs.Empty);
    Details.Properties.PropertiesSaved += (_, saved) => PropertiesSaved?.Invoke(this, new SavedProperties(item.BundleId, saved));
    Details.Properties.HandedOn += (_, _) => DocumentHandedOn?.Invoke(this, item.Title);
    Placeholder = placeholder ?? item.Image;
    FactParts = DescribeFacts(item, -1, 0);
    foreach (MatchingPage hit in item.MatchingPages)
    {
      if (hit.PageNumber >= 1)
      {
        Hits.Add(new ThumbnailItem(hit.SheetId, hit.PageNumber - 1) { IsCurrent = hit.SheetId == item.SheetId });
      }
    }

    long more = item.MatchingPageCount - Hits.Count;
    HitsNote = more > 0 ? string.Format(CultureInfo.InvariantCulture, "and {0:N0} more pages match", more) : string.Empty;
    OnPropertyChanged(nameof(HasHits));

    Task page = LoadPageAsync(item.SheetId, ct);
    Task sheets = LoadSheetsAsync(item, generation, ct);
    await Task.WhenAll(page, sheets);
  }

  private void OnDetailsTagFilterRequested(object? sender, Metadata.TagChipItem tag) => TagFilterRequested?.Invoke(this, tag);

  /// <summary>Cancels everything still loading.</summary>
  public void Dispose()
  {
    Details?.Dispose();
    _generation++;
    _pageGeneration++;
    _cancellation.Cancel();
    _cancellation.Dispose();
  }

  /// <summary>Closes the pane and cancels everything still loading.</summary>
  [RelayCommand]
  public void Close()
  {
    Reset();
  }

  /// <summary>
  /// Returns "No. 10423 · PDF · Contract · Alex Morgan · Page 3 of 12" in pieces; a missing number, file type, document type (POC-5), author or page is left out.
  /// </summary>
  /// <param name="item">The result.</param>
  /// <param name="index">The 0-based page shown, or -1 while unknown.</param>
  /// <param name="count">How many pages the bundle has, or 0 while unknown.</param>
  public static IReadOnlyList<DetailPart> DescribeFacts(SearchResultItem item, int index, int count)
  {
    ArgumentNullException.ThrowIfNull(item);

    List<DetailPart> parts = [];
    if (item.DocumentNumberText.Length > 0)
    {
      parts.Add(new DetailPart(item.DocumentNumberText));
    }

    if (item.TypeLabel is string type)
    {
      parts.Add(new DetailPart(type));
    }

    if (item.DocumentTypeName is string documentType)
    {
      parts.Add(new DetailPart(documentType, item.TypeLink));
    }

    if (item.AuthorLink is FilterLink author)
    {
      parts.Add(new DetailPart(author.Text, author));
    }

    if (item.StatusLink is FilterLink status)
    {
      parts.Add(new DetailPart(status.Text, status));
    }

    if (item.AssigneeLink is FilterLink assignee)
    {
      parts.Add(new DetailPart("Assigned to " + assignee.Text, assignee));
    }

    if (index >= 0 && count > 0)
    {
      parts.Add(new DetailPart(DocumentViewModel.DescribePage(index, count)));
    }

    return DetailPart.Join(parts);
  }

  /// <summary>Describes the previewed result again after its values changed (WORK-1).</summary>
  public void RefreshFacts()
  {
    if (Item is not null)
    {
      FactParts = DescribeFacts(Item, _sheets.Count > 0 ? _index : -1, _sheets.Count);
    }
  }

  /// <summary>Shows a matching page from the Hits tab, and goes back to the Preview tab.</summary>
  [RelayCommand(AllowConcurrentExecutions = true)]
  private Task ShowHitAsync(ThumbnailItem? hit)
  {
    if (hit is null || Item is null || !Hits.Contains(hit))
    {
      return Task.CompletedTask;
    }

    IsHitsTabSelected = false;
    for (int i = 0; i < _sheets.Count; i++)
    {
      if (_sheets[i].SheetId == hit.SheetId)
      {
        return i == _index && Pdf is not null ? Task.CompletedTask : GoToAsync(i);
      }
    }

    // The page list hasn't arrived (or lacks the page): show the page on its own.
    Placeholder = hit.Image;
    MarkCurrentHit(hit.SheetId);
    return LoadPageAsync(hit.SheetId, _cancellation.Token);
  }

  /// <summary>Shows the Preview tab.</summary>
  [RelayCommand]
  private void SelectPreviewTab()
  {
    IsHitsTabSelected = false;
    IsDetailsTabSelected = false;
    IsSimilarTabSelected = false;
  }

  /// <summary>Shows the Hits tab.</summary>
  [RelayCommand]
  private void SelectHitsTab() => IsHitsTabSelected = true;

  /// <summary>Shows the Details tab and loads the previewed bundle's facts and metadata the first time.</summary>
  [RelayCommand]
  private Task SelectDetailsTabAsync()
  {
    IsHitsTabSelected = false;
    IsSimilarTabSelected = false;
    IsDetailsTabSelected = true;
    return Details?.LoadAsync() ?? Task.CompletedTask;
  }

  /// <summary>Shows the Similar tab and loads the documents like the previewed one the first time (or after a failure).</summary>
  [RelayCommand]
  private Task SelectSimilarTabAsync()
  {
    IsHitsTabSelected = false;
    IsDetailsTabSelected = false;
    IsSimilarTabSelected = true;
    if (Item is not { } item || _similarGeneration == _generation)
    {
      return Task.CompletedTask;
    }

    return LoadSimilarAsync(item, _generation, _cancellation.Token);
  }

  partial void OnIsHitsTabSelectedChanged(bool value)
  {
    if (value)
    {
      IsDetailsTabSelected = false;
      IsSimilarTabSelected = false;
    }
  }

  private async Task LoadSimilarAsync(SearchResultItem item, int generation, CancellationToken ct)
  {
    _similarGeneration = generation;
    SimilarError = null;
    SimilarNote = string.Empty;
    IsSimilarLoading = true;
    try
    {
      SimilarDocuments similar = await _apiClient.GetSimilarAsync(item.BundleId, SimilarCount, ct);
      if (generation != _generation)
      {
        return;
      }

      TimeZoneInfo zone = _timeProvider.LocalTimeZone;
      foreach (SearchHit hit in similar.Hits)
      {
        if (hit.BundleId != item.BundleId)
        {
          Similar.Add(SearchResultItem.From(hit, zone, showMatchingPages: false));
        }
      }

      SimilarNote = Similar.Count == 0 ? NoSimilarNote : string.Empty;
    }
    catch (ScriniumApiException ex) when (generation == _generation)
    {
      SimilarError = ex.Message;

      // Showing the tab again asks again.
      _similarGeneration = -1;
    }
    catch (ScriniumApiException)
    {
      // Replaced by another result or closed; its error doesn't matter.
    }
    catch (OperationCanceledException) when (generation != _generation)
    {
      // Replaced by another result or closed.
    }
    finally
    {
      if (generation == _generation)
      {
        IsSimilarLoading = false;
      }
    }
  }

  private void MarkCurrentHit(Guid? sheetId)
  {
    foreach (ThumbnailItem hit in Hits)
    {
      hit.IsCurrent = hit.SheetId == sheetId;
    }
  }

  [RelayCommand(CanExecute = nameof(CanGoPrevious), AllowConcurrentExecutions = true)]
  private Task PreviousAsync() => CanGoPrevious ? GoToAsync(_index - 1) : Task.CompletedTask;

  [RelayCommand(CanExecute = nameof(CanGoNext), AllowConcurrentExecutions = true)]
  private Task NextAsync() => CanGoNext ? GoToAsync(_index + 1) : Task.CompletedTask;

  private Task GoToAsync(int index)
  {
    _index = index;
    Placeholder = null;
    RefreshPosition();
    return LoadPageAsync(_sheets[index].SheetId, _cancellation.Token);
  }

  private async Task LoadSheetsAsync(SearchResultItem item, int generation, CancellationToken ct)
  {
    try
    {
      BundleSheets bundle = await _apiClient.GetBundleSheetsAsync(item.BundleId, ct);
      if (generation != _generation)
      {
        return;
      }

      int index = -1;
      for (int i = 0; i < bundle.Sheets.Count; i++)
      {
        if (bundle.Sheets[i].SheetId == item.SheetId)
        {
          index = i;
          break;
        }
      }

      // A sheet no longer in the bundle keeps showing, but can't be flipped from.
      if (index >= 0)
      {
        _sheets = bundle.Sheets;
        _index = index;
        RefreshPosition();
      }
    }
    catch (ScriniumApiException ex) when (generation == _generation)
    {
      Error ??= ex.Message;
    }
    catch (ScriniumApiException)
    {
      // Replaced by another result or closed; its error doesn't matter.
    }
    catch (OperationCanceledException) when (generation != _generation)
    {
      // Replaced by another result or closed.
    }
  }

  private async Task LoadPageAsync(Guid sheetId, CancellationToken ct)
  {
    int pageGeneration = ++_pageGeneration;
    Pdf = null;
    Error = null;
    IsLoading = true;
    try
    {
      byte[] pdf = await _apiClient.GetPagePdfAsync(sheetId, ct);
      if (pageGeneration == _pageGeneration)
      {
        Pdf = pdf;
      }
    }
    catch (ScriniumApiException ex) when (pageGeneration == _pageGeneration)
    {
      Error = ex.Message;
    }
    catch (ScriniumApiException)
    {
      // Replaced by another page, result or Close.
    }
    catch (OperationCanceledException) when (pageGeneration != _pageGeneration)
    {
      // Replaced by another page, result or Close.
    }
    finally
    {
      if (pageGeneration == _pageGeneration)
      {
        IsLoading = false;
      }
    }
  }

  private CancellationToken Reset()
  {
    _generation++;
    _pageGeneration++;
    _cancellation.Cancel();
    _cancellation.Dispose();
    _cancellation = new CancellationTokenSource();
    _sheets = [];
    _index = 0;
    Item = null;
    Details?.Dispose();
    Details = null;
    Hits.Clear();
    HitsNote = string.Empty;
    IsHitsTabSelected = false;
    IsDetailsTabSelected = false;
    IsSimilarTabSelected = false;
    Similar.Clear();
    SimilarError = null;
    SimilarNote = string.Empty;
    IsSimilarLoading = false;
    _similarGeneration = -1;
    OnPropertyChanged(nameof(HasHits));
    FactParts = [];
    Pdf = null;
    Placeholder = null;
    Error = null;
    IsLoading = false;
    RefreshPosition();
    return _cancellation.Token;
  }

  private void RefreshPosition()
  {
    PageLabel = _sheets.Count == 0 ? string.Empty : DocumentViewModel.DescribePage(_index, _sheets.Count);
    if (Item is not null)
    {
      FactParts = DescribeFacts(Item, _sheets.Count == 0 ? -1 : _index, _sheets.Count);
    }

    OnPropertyChanged(nameof(CanGoPrevious));
    OnPropertyChanged(nameof(CanGoNext));
    OnPropertyChanged(nameof(CurrentSheetId));
    if (_sheets.Count > 0)
    {
      MarkCurrentHit(CurrentSheetId);
    }

    PreviousCommand.NotifyCanExecuteChanged();
    NextCommand.NotifyCanExecuteChanged();
  }
}