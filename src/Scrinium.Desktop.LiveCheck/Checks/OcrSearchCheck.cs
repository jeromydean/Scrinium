using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// ING-3: a fresh PNG "scan" has no text layer; its words exist only as pixels. The Ocr stage reads it through Tika's
/// Tesseract, so a search for a word that is only in the picture (<see cref="SyntheticScan.WordFor"/>) finds the upload as
/// one row with the word highlighted in its snippet.
/// </summary>
public sealed class OcrSearchCheck : ILiveCheck
{
  public string Name => "ocr-search";

  public string Description => "a word only in a scanned picture is found through OCR, as one row with the word in its snippet";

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
    string expectedDetail = string.Format(CultureInfo.InvariantCulture, "Page 1 of {0} · Uploaded ", upload.SheetCount);
    LiveSession.Expect(item.Detail.StartsWith(expectedDetail, StringComparison.Ordinal), $"The row's facts start with '{expectedDetail}' (got '{item.Detail}').");
    session.Note("Snippet: " + string.Concat(item.Snippet.Select(p => p.Match ? "[" + p.Text + "]" : p.Text)));
    LiveSession.Expect(
      item.Snippet.Any(p => p.Match && p.Text.Contains(word, StringComparison.OrdinalIgnoreCase)),
      $"The row's snippet highlights '{word}'.");
    session.SaveScreenshot("ocr-search");
  }
}