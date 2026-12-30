using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// ING-5: the text layer of a fresh PDF is read by Tika and indexed. A search for a word that only page 2's text holds
/// (not the file name, not the other pages) finds the upload as one row on page 2, with the word highlighted in its
/// snippet, and opens it on page 2.
/// </summary>
public sealed class PageTextSearchCheck : ILiveCheck
{
  public string Name => "page-text-search";

  public string Description => "a word only on sheet 2's text layer finds the upload on sheet 2 with a snippet, and opens it there";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string word = LiveUpload.PageTwoWordFor(runId);
    LiveUpload upload = await LiveUpload.CreateAsync(
      session.ApiClient,
      runId,
      LiveUpload.FileNameFor(runId),
      LiveUpload.SyntheticPdfWithWordOnPage2(runId),
      ContentTypes.Pdf,
      TimeProvider.System,
      ct);
    LiveSession.Expect(upload.SheetCount == LiveUpload.PageCount, $"The {LiveUpload.PageCount}-page PDF became {LiveUpload.PageCount} sheets (got {upload.SheetCount}).");

    SearchViewModel search = session.ViewModel.Search;
    TextBox searchBox = session.Find<TextBox>("SearchBox");
    session.Click(searchBox);
    searchBox.Clear();
    session.TypeText(word);
    session.PressKey(Key.Enter, PhysicalKey.Enter);
    await session.WaitForAsync(() => !search.IsSearching && search.Results.Count == 1, "one result for the sheet-2 word", ct);

    SearchResultItem item = search.Results[0];
    LiveSession.Expect(item.BundleId == upload.BundleId, "The result is the upload's bundle.");
    // UI-17: without a title in the file's metadata, the row's title names the document and the file.
    string expectedTitle = string.Format(CultureInfo.InvariantCulture, "Document {0} · {1}", upload.DocumentNumber, upload.FileName);
    LiveSession.Expect(item.Title == expectedTitle, $"The row's title reads '{expectedTitle}' (got '{item.Title}').");
    string expectedDetail = string.Format(CultureInfo.InvariantCulture, "Sheet 2 of {0} · Uploaded ", upload.SheetCount);
    LiveSession.Expect(item.Detail.StartsWith(expectedDetail, StringComparison.Ordinal), $"The row's facts start with '{expectedDetail}' (got '{item.Detail}').");
    session.Note("Snippet: " + string.Concat(item.Snippet.Select(p => p.Match ? "[" + p.Text + "]" : p.Text)));
    LiveSession.Expect(
      item.Snippet.Any(p => p.Match && p.Text.Contains(word, StringComparison.OrdinalIgnoreCase)),
      $"The row's snippet highlights '{word}'.");
    session.SaveScreenshot("page-text-search");

    ListBox results = session.Find<ListBox>("ResultsList");
    Dispatcher.UIThread.RunJobs();
    Control row = results.ContainerFromIndex(0)
      ?? throw new LiveCheckFailedException("The result row is not shown.");
    session.DoubleClick(row);
    await session.WaitForAsync(
      () => session.ViewModel.Documents.ActiveDocument is { IsLoading: false } shown && shown.PageCount == upload.SheetCount,
      "the upload's tab to open",
      ct);
    DocumentViewModel viewer = session.ActiveDocument;
    LiveSession.Expect(viewer.CurrentIndex == 1, $"The viewer opens on sheet 2 (got sheet {viewer.CurrentIndex + 1}).");
    string expectedLabel = DocumentViewModel.DescribePage(1, upload.SheetCount);
    LiveSession.Expect(session.ShownPage() == expectedLabel, $"The toolbar shows '{expectedLabel}'.");
    session.SaveScreenshot("page-text-search-viewer");
  }
}