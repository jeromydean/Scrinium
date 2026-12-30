using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;
using Scrinium.Desktop.Docking;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-18 and VIEW-2 in the real web view. Opens a fresh PDF whose page 1 holds a word, with that word to find: the text
/// layer holds the word and draws a mark on it; zoom in and rotate redraw the page without loading it again, and after the
/// rotation every text span still sits over the page. Then opens a fresh scan, with the word only its picture holds to
/// find: the page is an OCR page, its OCR text layer holds the word and marks it, "Show OCR text" tints it, and a rotation
/// keeps the spans over the page. UI-38: a real click in the page closes the Details flyout (Windows). Saves screen captures (Windows). Runs with <c>--real-window</c> only.
/// </summary>
public sealed class ViewerWebViewCheck : ILiveCheck
{
  private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(700);

  public string Name => "viewer-webview";

  public string Description => "text layer and find marks, zoom and rotate without a reload, spans stay on the sheet; a scan's OCR layer is found, marked and tinted, also on a scan that lies 20 degrees off";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    string word = LiveUpload.FindWordFor(runId);
    LiveUpload pdf = await LiveUpload.CreateAsync(
      session.ApiClient, runId, LiveUpload.FileNameFor(runId), LiveUpload.SyntheticPdfWithFindWord(runId), ContentTypes.Pdf, TimeProvider.System, ct);
    (DocumentViewModel document, PdfPageView page) = await OpenAsync(session, pdf.BundleId, word, ct);
    ViewerDiagnostics shown = await WaitForDiagnosticsAsync(session, page, d => d.Text is not null && d.Marks > 0, "the PDF's text layer and its find mark", ct);
    session.Note(Describe("PDF", shown));
    LiveSession.Expect(shown.Text?.Contains(word, StringComparison.Ordinal) == true, $"The text layer holds '{word}'.");
    LiveSession.Expect(!shown.IsOcr && !document.IsOcrPage, "The PDF's own text is not an OCR layer.");
    LiveSession.Expect(document.FindStatus == "1 of 2", $"Find reads '1 of 2' (got '{document.FindStatus}').");
    // UI-18a: the fitted page refits once the vertical scrollbar has taken its width.
    LiveSession.Expect(shown.Fit == "width", $"The sheet opens in Fit width (got {shown.Fit ?? "none"}).");
    await WaitForDiagnosticsAsync(session, page, d => !d.OverflowsWidth, "Fit width to fill the pane without a sideways scrollbar", ct);
    string loadId = shown.LoadId ?? throw new LiveCheckFailedException("The sheet reports no load id.");
    await SaveCaptureAsync(session, "viewer-webview-pdf", ct);
    await ExpectPageClickClosesFlyoutAsync(session, document, page, ct);

    int before = shown.Percent;
    document.ZoomInCommand.Execute(null);
    ViewerDiagnostics zoomed = await WaitForDiagnosticsAsync(session, page, d => d.Percent > before, "the sheet to zoom in", ct);
    session.Note(Describe("Zoomed", zoomed));
    LiveSession.Expect(zoomed.Marks > 0, "The mark is drawn again after zooming.");

    document.RotateCommand.Execute(null);
    ViewerDiagnostics rotated = await WaitForDiagnosticsAsync(session, page, d => d.Rotation == 90 && d.Spans > 0, "the sheet to rotate", ct);
    session.Note(Describe("Rotated", rotated));
    LiveSession.Expect(rotated.SpansOnPage == rotated.Spans, $"Every span sits over the rotated page ({rotated.SpansOnPage} of {rotated.Spans}).");
    LiveSession.Expect(rotated.Marks > 0, "The mark is drawn again after rotating.");
    LiveSession.Expect(rotated.LoadId == loadId && page.LoadCount == 1, "Zoom and rotate redraw the sheet without loading it again.");
    await SaveCaptureAsync(session, "viewer-webview-rotated", ct);

    string scanRunId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string scanWord = SyntheticScan.WordFor(scanRunId);
    LiveUpload scan = await LiveUpload.CreateAsync(
      session.ApiClient, scanRunId, SyntheticScan.FileNameFor(scanRunId), SyntheticScan.Png(scanRunId), ContentTypes.Png, TimeProvider.System, ct);
    (DocumentViewModel scanDocument, PdfPageView scanPage) = await OpenAsync(session, scan.BundleId, scanWord, ct);
    ViewerDiagnostics ocr = await WaitForDiagnosticsAsync(session, scanPage, d => d.Text is not null && d.IsOcr, "the scan's OCR text layer", ct);
    session.Note(Describe("Scan", ocr));
    LiveSession.Expect(ocr.Text?.Contains(scanWord, StringComparison.OrdinalIgnoreCase) == true, $"The OCR text layer holds '{scanWord}'.");
    LiveSession.Expect(ocr.Marks > 0, "Find marks the word on the scan.");
    LiveSession.Expect(!ocr.Tinted, "The OCR text is not tinted until asked.");
    await session.WaitForAsync(() => scanDocument.IsOcrPage, "the viewer to learn the sheet is an OCR sheet", ct);
    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(OcrToggle(session).IsEffectivelyEnabled, "'Show OCR text' is enabled on the OCR page.");

    scanDocument.ShowOcrText = true;
    ViewerDiagnostics tinted = await WaitForDiagnosticsAsync(session, scanPage, d => d.Tinted, "the OCR text to be tinted", ct);
    session.Note(Describe("Tinted", tinted));
    await SaveCaptureAsync(session, "viewer-webview-ocr", ct);

    scanDocument.RotateCommand.Execute(null);
    ViewerDiagnostics scanRotated = await WaitForDiagnosticsAsync(session, scanPage, d => d.Rotation == 90 && d.Spans > 0, "the scan to rotate", ct);
    session.Note(Describe("Scan rotated", scanRotated));
    LiveSession.Expect(scanRotated.SpansOnPage == scanRotated.Spans, $"Every OCR span sits over the rotated scan ({scanRotated.SpansOnPage} of {scanRotated.Spans}).");
    LiveSession.Expect(scanRotated.Tinted && scanRotated.Marks > 0, "The tint and the mark stay after rotating.");
    await SaveCaptureAsync(session, "viewer-webview-ocr-rotated", ct);
    await TiltedScanAsync(session, ct);
  }

  // ING-10: a scan 20 degrees off is read from a straightened copy, but shown as uploaded: its words are found and
  // marked on the tilted page. The screenshot shows whether the tint covers the tilted words.
  private static async Task TiltedScanAsync(LiveSession session, CancellationToken ct)
  {
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string word = SyntheticScan.WordFor(runId);
    LiveUpload upload = await LiveUpload.CreateAsync(
      session.ApiClient, runId, SyntheticScan.FileNameFor(runId), SyntheticScan.TiltedPng(runId), ContentTypes.Png, TimeProvider.System, ct);
    (DocumentViewModel document, PdfPageView page) = await OpenAsync(session, upload.BundleId, word, ct);
    ViewerDiagnostics shown = await WaitForDiagnosticsAsync(session, page, d => d.Text is not null && d.IsOcr, "the tilted scan's OCR text layer", ct);
    session.Note(Describe("Tilted scan", shown));
    LiveSession.Expect(shown.Text?.Contains(word, StringComparison.OrdinalIgnoreCase) == true, $"The tilted scan's OCR text layer holds '{word}'.");
    LiveSession.Expect(shown.Marks > 0, "Find marks the word on the tilted scan.");
    LiveSession.Expect(shown.SpansOnPage == shown.Spans, $"Every OCR span sits over the tilted scan ({shown.SpansOnPage} of {shown.Spans}).");
    document.ShowOcrText = true;
    await WaitForDiagnosticsAsync(session, page, d => d.Tinted, "the tilted scan's OCR text to be tinted", ct);
    await SaveCaptureAsync(session, "viewer-webview-ocr-tilted", ct);
  }

  // UI-38: the page is a native control, so the app only learns of a click in it from viewer.js.
  private static async Task ExpectPageClickClosesFlyoutAsync(LiveSession session, DocumentViewModel document, PdfPageView page, CancellationToken ct)
  {
    if (!OperatingSystem.IsWindows())
    {
      return;
    }

    document.DetailsPanel.Toggle();
    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(document.DetailsPanel.IsFlyout, "Details opens as a flyout over the sheet.");
    PixelRect area = RealInput.ScreenRect(page);
    await RealInput.ClickAsync(new PixelPoint(area.X + (area.Width / 3), area.Y + (area.Height / 2)));
    await session.WaitForAsync(() => !document.DetailsPanel.IsOpen, "a click in the sheet to close the Details flyout", ct);
    session.Note("A click in the sheet closed the Details flyout.");
  }

  private static async Task<(DocumentViewModel Document, PdfPageView Page)> OpenAsync(LiveSession session, Guid bundleId, string findQuery, CancellationToken ct)
  {
    DocumentWorkspaceViewModel workspace = session.ViewModel.Documents;
    DockWorkspaceSync sync = session.Window.DockSync ?? throw new LiveCheckFailedException("The window has no dock.");
    BundleSheets sheets = await session.ApiClient.GetBundleSheetsAsync(bundleId, ct);
    LiveSession.Expect(sheets.Sheets.Count > 0, $"Bundle {bundleId} has sheets.");
    await workspace.OpenAsync(bundleId, sheets.Sheets[0].SheetId, findQuery);
    DocumentViewModel document = workspace.Documents.Single(d => d.BundleId == bundleId);
    await session.WaitForAsync(
      () => workspace.ActiveDocument == document && !document.IsLoading && !document.IsFinding && sync.TabOf(document)?.CreatedView?.Page is { LoadCount: > 0 },
      $"document {sheets.DocumentNumber}'s page to load in its web view",
      ct);
    PdfPageView page = sync.TabOf(document)?.CreatedView?.Page ?? throw new LiveCheckFailedException($"Document {sheets.DocumentNumber} has no page view.");
    return (document, page);
  }

  private static async Task<ViewerDiagnostics> WaitForDiagnosticsAsync(LiveSession session, PdfPageView page, Func<ViewerDiagnostics, bool> condition, string what, CancellationToken ct)
  {
    ViewerDiagnostics? last = null;
    using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
    {
      timeout.CancelAfter(LiveSession.DefaultWait);
      while (!timeout.IsCancellationRequested)
      {
        last = ViewerDiagnostics.Parse(await page.GetDiagnosticsAsync());
        if (last is not null && !last.Busy && condition(last))
        {
          return last;
        }

        try
        {
          await Task.Delay(150, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
          break;
        }
      }
    }

    ct.ThrowIfCancellationRequested();
    throw new LiveCheckFailedException($"Timed out waiting for {what} (last: {(last is null ? "none" : Describe("page", last))}).");
  }

  private static ToggleButton OcrToggle(LiveSession session) => session.Find<ToggleButton>("OcrTextLayerButton");

  private static string Describe(string step, ViewerDiagnostics d) =>
    string.Format(
      CultureInfo.InvariantCulture,
      "{0}: {1}% rotation {2}, {3} span(s), {4} on the sheet, {5} mark(s), OCR {6}, tinted {7}, text {8} chars",
      step,
      d.Percent,
      d.Rotation,
      d.Spans,
      d.SpansOnPage,
      d.Marks,
      d.IsOcr,
      d.Tinted,
      d.Text?.Length ?? 0);

  // The window as the screen shows it, web view included (Windows), once the web view has shown its last draw.
  private static async Task SaveCaptureAsync(LiveSession session, string name, CancellationToken ct)
  {
    if (!OperatingSystem.IsWindows())
    {
      return;
    }

    await Task.Delay(SettleTime, ct);
    Dispatcher.UIThread.RunJobs();
    Window window = session.Window;
    PixelRect area = new(window.PointToScreen(default), PixelSize.FromSize(window.ClientSize, window.RenderScaling));
    Directory.CreateDirectory(session.OutputDirectory);
    string path = Path.GetFullPath(Path.Combine(session.OutputDirectory, name + ".png"));
    ScreenPixels.SavePng(NativeDesktop.CaptureScreen(area), area.Size, path);
    session.Note("Screen capture: " + path);
  }
}