using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// SEARCH-24: words match across the pages of a document. A search for two words on different pages finds the upload, lists both
/// pages and opens on one of them; as a phrase they find nothing, and leaving one out leaves the whole document out.
/// </summary>
public sealed class BundleMatchingCheck : ILiveCheck
{
  public string Name => "bundle-matching";

  public string Description => "two words on different pages find the document and open it on one of them; a phrase or a left-out word does not";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    (string first, string second) = LiveUpload.SplitWordsFor(runId);
    LiveUpload upload = await LiveUpload.CreateAsync(
      session.ApiClient,
      runId,
      LiveUpload.FileNameFor(runId),
      LiveUpload.SyntheticPdfWithSplitWords(runId),
      ContentTypes.Pdf,
      TimeProvider.System,
      ct);
    LiveSession.Expect(upload.SheetCount == LiveUpload.PageCount, $"The PDF became {LiveUpload.PageCount} sheets (got {upload.SheetCount}).");

    SearchViewModel search = session.ViewModel.Search;
    Search(session, '"' + first + " " + second + '"');
    await session.WaitForAsync(() => !search.IsSearching && search.HasAnswered && search.Results.Count == 0, "no result for the two words as a phrase", ct);

    Search(session, first + " -" + second);
    await session.WaitForAsync(() => !search.IsSearching && search.HasAnswered && search.Results.Count == 0, "no result when the word of another page is left out", ct);

    Search(session, first + " " + second);
    await session.WaitForAsync(() => !search.IsSearching && search.Results.Count == 1, "one result for two words on different pages", ct);

    SearchResultItem item = search.Results[0];
    LiveSession.Expect(item.BundleId == upload.BundleId, "The result is the upload's bundle.");
    LiveSession.Expect(
      item.MatchingPages.Select(p => p.PageNumber).SequenceEqual(LiveUpload.SplitWordPages),
      $"The row's matching pages are 2 and 3 (got {string.Join(", ", item.MatchingPages.Select(p => p.PageNumber))}).");
    session.Note("Snippet: " + string.Concat(item.Snippet.Select(p => p.Match ? "[" + p.Text + "]" : p.Text)));
    LiveSession.Expect(
      item.Snippet.Any(p => p.Match && (p.Text.Contains(first, StringComparison.OrdinalIgnoreCase) || p.Text.Contains(second, StringComparison.OrdinalIgnoreCase))),
      "The row's snippet highlights one of the words.");
    Dispatcher.UIThread.RunJobs();
    session.SaveScreenshot("bundle-matching-results");

    Control row = session.Find<ListBox>("ResultsList").ContainerFromIndex(0)
      ?? throw new LiveCheckFailedException("The result row is not shown.");
    session.DoubleClick(row);
    await session.WaitForAsync(
      () => session.ViewModel.Documents.ActiveDocument is { IsLoading: false } shown && shown.PageCount == upload.SheetCount,
      "the upload's tab to open",
      ct);
    int openedPage = session.ActiveDocument.CurrentIndex + 1;
    LiveSession.Expect(LiveUpload.SplitWordPages.Contains(openedPage), $"The document opens on a page with one of the words, 2 or 3 (got page {openedPage}).");
    session.SaveScreenshot("bundle-matching-viewer");
  }

  private static void Search(LiveSession session, string text)
  {
    TextBox searchBox = session.Find<TextBox>("SearchBox");
    session.Click(searchBox);
    searchBox.Clear();
    session.TypeText(text);
    session.PressKey(Key.Enter, PhysicalKey.Enter);
  }
}