using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-17 (with UI-10 and UI-15): on the real server, an upload-date chip and its removal search at once,
/// the sort box re-sorts, a click on a row opens the preview with the real page PDF, the preview flips
/// pages and opens the viewer at the page it shows, and the search help opens. UI-27: at the window's minimum
/// width the results column keeps 480 px beside the preview, with the filters open over it or not (UI-44).
/// UI-43: Refresh runs the search again and keeps the document selected.
/// </summary>
public sealed class SearchScreenCheck : ILiveCheck
{
  public string Name => "search-screen";

  public string Description => "date chip and its removal search at once, sort re-sorts, the preview shows real pages, flips and opens the viewer, help opens; results column at 1100 px; Refresh keeps the selection";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    SearchViewModel search = session.ViewModel.Search;
    PreviewViewModel preview = search.Preview;
    int count = session.Upload.SheetCount;

    await session.SearchForUploadAsync(ct);
    SearchResultItem item = search.Results[0];
    await session.WaitForAsync(() => item.Image is not null || item.HasFailed, "the row's thumbnail to load", ct);
    LiveSession.Expect(!item.HasFailed, "The row's thumbnail loaded (UI-10: rows on screen fetch theirs).");

    // An upload-date chip searches at once; the upload is from today.
    // The chips sit below the filter panel's fold since file types became one column (POC-6).
    session.OpenFilters();
    Control todayChip = session.Find<Control>("UploadedTodayChip");
    todayChip.BringIntoView();
    Dispatcher.UIThread.RunJobs();
    session.Click(todayChip);
    await FiltersAppliedAsync(session, ct);
    LiveSession.Expect(search.Results.Count == 1, "'Uploaded today' keeps the row.");
    // UI-46: the date shows on its quick filter button instead of a chip.
    LiveSession.Expect(search.QuickFilters.Date.HasSelection && search.FilterChips.Count == 0, $"The Date button shows the range (got '{search.QuickFilters.Date.Text}', {search.FilterChips.Count} chips).");

    session.CloseFilters();
    session.Click(ClearDateButton(session));
    await FiltersAppliedAsync(session, ct);
    LiveSession.Expect(!search.QuickFilters.Date.HasSelection, "The button's x clears its filter.");
    LiveSession.Expect(search.Results.Count == 1, "The row is still found without the filter.");

    // The sort box searches again in the chosen order.
    ComboBox sortBox = session.Find<ComboBox>("SortBox");
    sortBox.SelectedItem = SearchSortFieldOption.For(SearchSortField.Uploaded);
    Dispatcher.UIThread.RunJobs();
    await session.WaitForAsync(() => !search.IsSearching, "the re-sorted search", ct);
    LiveSession.Expect(search.SearchError is null, $"The sorted search succeeded (error: {search.SearchError}).");
    LiveSession.Expect(search.Results.Count == 1, "The sorted search still finds the row.");

    // A click on the row opens the preview with the real page PDF.
    item = search.Results[0];
    session.Click(Row(session));
    await session.WaitForAsync(() => preview.IsOpen && !preview.IsLoading && preview.Pdf is not null && preview.PageLabel.Length > 0, "the preview to load", ct);
    LiveSession.Expect(preview.Error is null, $"The preview loaded without an error (got '{preview.Error}').");
    LiveSession.Expect(session.Find<Border>("PreviewPanel").IsVisible, "The preview pane is shown.");
    LiveSession.Expect(IsPdf(preview.Pdf), "The preview holds the sheet's PDF.");
    LiveSession.Expect(preview.PageLabel == DocumentViewModel.DescribePage(0, count), $"The preview reads '{DocumentViewModel.DescribePage(0, count)}' (got '{preview.PageLabel}').");
    session.Note("Preview facts: " + preview.Facts);
    session.SaveScreenshot("search-screen");
    await ResultsColumn.CheckAsync(session, "search-screen-1100", ct);

    // Refresh (UI-43) runs the search again and keeps the document selected.
    session.Click(session.Find<Button>("RefreshResultsButton"));
    await session.WaitForAsync(() => !search.IsSearching && search.Results.Count > 0 && !ReferenceEquals(search.Results[0], item), "the refreshed results", ct);
    LiveSession.Expect(search.SearchError is null, $"The refresh succeeded (error: {search.SearchError}).");
    LiveSession.Expect(search.SelectedResult?.BundleId == item.BundleId, "The bundle is still selected after Refresh.");
    await session.WaitForAsync(() => preview.IsOpen && !preview.IsLoading && preview.Pdf is not null && preview.PageLabel.Length > 0, "the preview to load again", ct);

    // Flipping shows the next page, and Open opens the viewer at it.
    session.Click(session.Find<Button>("PreviewNextButton"));
    await session.WaitForAsync(() => !preview.IsLoading && preview.CurrentSheetId != item.SheetId && preview.Pdf is not null, "the preview's next sheet", ct);
    LiveSession.Expect(preview.PageLabel == DocumentViewModel.DescribePage(1, count), $"Next shows sheet 2 (got '{preview.PageLabel}').");
    Guid shown = preview.CurrentSheetId ?? Guid.Empty;

    session.Click(session.Find<Button>("PreviewOpenButton"));
    await session.WaitForAsync(
      () => session.ViewModel.Documents.ActiveDocument is { IsLoading: false } opened && opened.PageCount == count,
      "a tab to open from the preview",
      ct);
    DocumentViewModel viewer = session.ActiveDocument;
    LiveSession.Expect(viewer.CurrentIndex == 1, $"The viewer opens at the sheet the preview showed (index {viewer.CurrentIndex}).");
    LiveSession.Expect(viewer.Thumbnails[viewer.CurrentIndex].SheetId == shown, "The viewer shows the preview's sheet.");
    session.ViewModel.Documents.Close(viewer);
    Dispatcher.UIThread.RunJobs();

    // The search help (UI-15).
    Button help = session.Find<Button>("SearchHelpButton");
    session.Click(help);
    LiveSession.Expect(help.Flyout is Flyout { IsOpen: true }, "The search help opens.");
    LiveSession.Expect(ToolTip.GetTip(session.Find<TextBox>("SearchBox")) as string == SearchSyntaxHelp.ToolTip, "The search box's tooltip mentions the help.");
    session.SaveScreenshot("search-syntax-help");
    help.Flyout?.Hide();
    Dispatcher.UIThread.RunJobs();
  }

  // The panel's chips search on their own after a short pause.
  private static async Task FiltersAppliedAsync(LiveSession session, CancellationToken ct)
  {
    SearchViewModel search = session.ViewModel.Search;
    await session.WaitForAsync(() => search.PendingFilterApply.IsCompleted && !search.IsSearching, "the filter change to search", ct);
    LiveSession.Expect(search.SearchError is null, $"The filtered search succeeded (error: {search.SearchError}).");
  }

  private static bool IsPdf(byte[]? pdf) =>
    pdf is { Length: > 4 } && pdf[0] == (byte)'%' && pdf[1] == (byte)'P' && pdf[2] == (byte)'D' && pdf[3] == (byte)'F';

  private static Button ClearDateButton(LiveSession session)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<QuickFilterButton>("QuickDateFilter").GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ClearButton");
  }

  private static Control Row(LiveSession session)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<ListBox>("ResultsList").ContainerFromIndex(0)
      ?? throw new LiveCheckFailedException("The result row is not shown.");
  }
}