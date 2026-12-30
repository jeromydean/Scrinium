using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// ING-3: a fresh PNG "scan" has no text layer; its words exist only as pixels. The Ocr stage reads it through Tika's
/// Tesseract, so a search for a word that is only in the picture (<see cref="SyntheticScan.WordFor"/>) finds the upload as
/// one row with the word highlighted in its snippet. Opened beside the search, the scan has the compact toolbar, whose More
/// menu shows and hides the OCR text (UI-39).
/// </summary>
public sealed class OcrSearchCheck : ILiveCheck
{
  public string Name => "ocr-search";

  public string Description => "a word only in a scanned picture is found through OCR, as one row with the word in its snippet; the compact toolbar's More menu shows and hides its OCR text";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string word = SyntheticScan.WordFor(runId);
    session.Note("Scan word: " + word);
    LiveUpload upload = await LiveUpload.CreateAsync(
      session.ApiClient,
      runId,
      SyntheticScan.FileNameFor(runId),
      SyntheticScan.Png(runId),
      ContentTypes.Png,
      TimeProvider.System,
      ct);
    LiveSession.Expect(upload.SheetCount == 1, $"The PNG became one sheet (got {upload.SheetCount}).");

    SearchViewModel search = session.ViewModel.Search;
    TextBox searchBox = session.Find<TextBox>("SearchBox");
    session.Click(searchBox);
    searchBox.Clear();
    session.TypeText(word);
    session.PressKey(Key.Enter, PhysicalKey.Enter);
    await session.WaitForAsync(() => !search.IsSearching && search.Results.Count == 1, "one result for the word in the scan", ct);

    SearchResultItem item = search.Results[0];
    LiveSession.Expect(item.BundleId == upload.BundleId, "The result is the upload's bundle.");
    // UI-17: without a title in the file's metadata, the row's title names the document and the file.
    string expectedTitle = string.Format(CultureInfo.InvariantCulture, "Document {0} · {1}", upload.DocumentNumber, upload.FileName);
    LiveSession.Expect(item.Title == expectedTitle, $"The row's title reads '{expectedTitle}' (got '{item.Title}').");
    string expectedDetail = string.Format(CultureInfo.InvariantCulture, "Sheet 1 of {0} · Uploaded ", upload.SheetCount);
    LiveSession.Expect(item.Detail.StartsWith(expectedDetail, StringComparison.Ordinal), $"The row's facts start with '{expectedDetail}' (got '{item.Detail}').");
    session.Note("Snippet: " + string.Concat(item.Snippet.Select(p => p.Match ? "[" + p.Text + "]" : p.Text)));
    LiveSession.Expect(
      item.Snippet.Any(p => p.Match && p.Text.Contains(word, StringComparison.OrdinalIgnoreCase)),
      $"The row's snippet highlights '{word}'.");
    session.SaveScreenshot("ocr-search");
    await MoreMenuAsync(session, upload, ct);
  }

  // UI-39. The headless window has no web view, so the check reports the page as viewer.js would;
  // ViewerWebViewCheck covers that report and the tint on the real page.
  private static async Task MoreMenuAsync(LiveSession session, LiveUpload upload, CancellationToken ct)
  {
    DocumentWorkspaceViewModel workspace = session.ViewModel.Documents;
    Control row = session.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    session.Click(row);
    session.PressKey(Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control, null);
    await session.WaitForAsync(() => workspace.Documents.Any(d => d.BundleId == upload.BundleId && d is { IsShown: true, IsLoading: false }), "the scan in a beside pane", ct);
    DocumentViewModel document = workspace.Documents.Single(d => d.BundleId == upload.BundleId);
    Button more = session.Find<Button>("MoreToolsButton");
    await session.WaitForAsync(() => more.IsEffectivelyVisible, "the compact toolbar's More button", ct);
    MenuFlyout menu = more.Flyout as MenuFlyout ?? throw new LiveCheckFailedException("The More button has no menu.");
    MenuItem entry = menu.Items.OfType<MenuItem>().Single(i => i.Name == "MoreOcrTextItem");

    session.Click(more);
    LiveSession.Expect(menu.IsOpen && !entry.IsEffectivelyEnabled, "'Show OCR text' is disabled until the viewer reports an OCR page.");
    document.ReportPage(new PageInfo(100, true, true, 0));
    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(entry.IsEffectivelyEnabled && !entry.IsChecked, "On an OCR page the entry is enabled and not checked.");
    LiveSession.ClickInPopup(entry);
    LiveSession.Expect(document.ShowOcrText && document.View.ShowOcrText, "Choosing 'Show OCR text' shows the OCR text.");

    session.Click(more);
    LiveSession.Expect(menu.IsOpen && entry.IsChecked, "Opened again, the menu shows the entry checked.");
    session.SaveScreenshot("ocr-more-menu");
    LiveSession.ClickInPopup(entry);
    LiveSession.Expect(!document.ShowOcrText && !document.View.ShowOcrText, "Choosing it again hides the OCR text.");
  }
}