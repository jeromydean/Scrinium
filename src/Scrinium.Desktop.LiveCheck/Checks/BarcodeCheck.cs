using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// ING-8: the barcodes of a fresh PDF are read, indexed and shown. Page 2 has a Code 128 and a QR code whose values are not
/// printed anywhere. A search for a value finds the upload on page 2, and the inspector's Text tab lists both codes above
/// the page's text, each with a working copy button.
/// </summary>
public sealed class BarcodeCheck : ILiveCheck
{
  public string Name => "barcodes";

  public string Description => "a barcode's value finds the upload on its page, and the inspector's Text tab lists the page's barcodes";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    // Another id than the file name's, so only the barcodes hold these values.
    string codeId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string number = "LC-" + codeId[..14].ToUpperInvariant();
    string address = "https://example.com/live-check/" + codeId[14..];
    byte[] pdf = SyntheticPdf.CreateTextDocument(
      [["Synthetic barcode check", "This page has no barcode."], ["Synthetic barcode check", "Two barcodes are on this page."]],
      null,
      [
        new SyntheticPdfBarcode(1, SyntheticBarcode.Create(BarcodeType.Code128, number), 80, 500, 0.9),
        new SyntheticPdfBarcode(1, SyntheticBarcode.Create(BarcodeType.Qr, address), 80, 330, 2.5),
      ]);
    LiveUpload upload = await LiveUpload.CreateAsync(session.ApiClient, runId, LiveUpload.FileNameFor(runId), pdf, ContentTypes.Pdf, TimeProvider.System, ct);
    LiveSession.Expect(upload.SheetCount == 2, $"The PDF became 2 sheets (got {upload.SheetCount}).");

    await SearchAsync(session, address, ct);
    LiveSession.Expect(session.ViewModel.Search.Results[0].BundleId == upload.BundleId, "The QR code's address finds the upload.");
    await SearchAsync(session, number.ToLowerInvariant(), ct);
    SearchResultItem item = session.ViewModel.Search.Results[0];
    LiveSession.Expect(item.BundleId == upload.BundleId, "The Code 128 value, in lower case, finds the upload.");
    LiveSession.Expect(item.Detail.StartsWith("Sheet 2 of 2 · ", StringComparison.Ordinal), $"The result is sheet 2 (got '{item.Detail}').");
    session.SaveScreenshot("barcodes-search");

    Dispatcher.UIThread.RunJobs();
    Control row = session.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    session.DoubleClick(row);
    await session.WaitForAsync(() => session.ViewModel.Documents.ActiveDocument is { IsLoading: false, PageCount: 2 }, "the upload's tab to open", ct);
    DocumentViewModel document = session.ActiveDocument;
    LiveSession.Expect(document.CurrentIndex == 1, $"The viewer opens on page 2 (got page {document.CurrentIndex + 1}).");

    session.PinDetails();
    session.Click(session.Find<Button>("InspectorTabText"));
    await session.WaitForAsync(() => document.Inspector.HasPageBarcodes, "the page's barcodes in the Text tab", ct);
    Dispatcher.UIThread.RunJobs();
    session.SaveScreenshot("barcodes-inspector");
    string shown = string.Join(", ", document.Inspector.PageBarcodes.Select(b => b.TypeText + " " + b.Value));
    LiveSession.Expect(shown == $"Code 128 {number}, QR code {address}", $"The Text tab lists both barcodes (got '{shown}').");
    LiveSession.Expect(!document.Inspector.PageText.Contains(number, StringComparison.OrdinalIgnoreCase), "The value is not in the page's text.");

    List<Button> copies = [.. session.Find<Control>("PageBarcodesSection").GetVisualDescendants().OfType<Button>().Where(b => b.Name == "CopyBarcodeButton")];
    LiveSession.Expect(copies.Count == 2, $"Each barcode has a copy button (got {copies.Count}).");
    LiveSession.Expect(AutomationProperties.GetName(copies[0]) == "Copy Code 128 " + number, "The copy button names its barcode.");
    session.Click(copies[0]);
    await session.WaitForAsync(() => copies[0].Content as string == "Copied", "the copy button to say 'Copied'", ct);

    session.Click(session.Find<Button>("PreviousPageButton"));
    await session.WaitForAsync(() => document.Inspector.PageText.Contains("no barcode", StringComparison.Ordinal), "page 1's text", ct);
    LiveSession.Expect(!session.Find<Control>("PageBarcodesSection").IsEffectivelyVisible, "A page without barcodes shows no barcode list.");
    session.SaveScreenshot("barcodes-inspector-none");
  }

  private static async Task SearchAsync(LiveSession session, string value, CancellationToken ct)
  {
    TextBox searchBox = session.Find<TextBox>("SearchBox");
    session.Click(searchBox);
    searchBox.Clear();
    session.TypeText(value);
    session.PressKey(Key.Enter, PhysicalKey.Enter);
    SearchViewModel search = session.ViewModel.Search;
    await session.WaitForAsync(() => !search.IsSearching && search.Results.Count == 1, $"one result for '{value}'", ct);
  }
}