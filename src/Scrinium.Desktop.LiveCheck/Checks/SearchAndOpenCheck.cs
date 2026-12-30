using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Scrinium.Client;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-2, UI-3 and SEARCH-2: the upload is found as one row (one hit per bundle, "Page 1 of 3 · file name · Uploaded day") by typing in the search box, opens in a document tab by
/// double-click at page 1 with real page PDFs, flips with Next, and Escape goes back to the results with the tab still open (DOCK-1).
/// </summary>
public sealed class SearchAndOpenCheck : ILiveCheck
{
  public string Name => "search-and-open";

  public string Description => "search finds the upload, double-click opens it, Next flips, Escape goes back to the list and keeps the tab";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveUpload upload = session.Upload;
    await session.SearchForUploadAsync(ct);
    LiveSession.Expect(session.Find<ListBox>("ResultsList").ItemCount == 1, "The results list shows one row for the bundle.");
    // UI-17: without a title in the file's metadata, the row's title names the document and the file.
    string expectedRowTitle = string.Format(CultureInfo.InvariantCulture, "Document {0} · {1}", upload.DocumentNumber, upload.FileName);
    LiveSession.Expect(session.ViewModel.Search.Results[0].Title == expectedRowTitle, $"The row's title reads '{expectedRowTitle}'.");
    string expectedDetail = string.Format(CultureInfo.InvariantCulture, "Sheet 1 of {0} · Uploaded ", upload.SheetCount);
    LiveSession.Expect(session.ViewModel.Search.Results[0].Detail.StartsWith(expectedDetail, StringComparison.Ordinal), $"The row's detail starts with '{expectedDetail}'.");
    session.SaveScreenshot("search-results");

    await session.OpenUploadAsync(ct);
    DocumentViewModel viewer = session.ActiveDocument;
    // UI-14: once the details load, the tab names the number and the file (the live PDF has no title of its own).
    string expectedTitle = DocumentTitle.ForTab(upload.DocumentNumber, null, null, upload.FileName);
    await session.WaitForAsync(() => viewer.Title == expectedTitle, $"the bundle tab's title to read '{expectedTitle}'", ct);
    string expectedLabel = DocumentViewModel.DescribePage(0, upload.SheetCount);
    LiveSession.Expect(session.ShownPage() == expectedLabel, $"The toolbar shows '{expectedLabel}'.");
    LiveSession.Expect(!session.Find<TextBlock>("ViewerErrorText").IsVisible, "No page error is shown (got: " + viewer.PageError + ").");
    byte[] firstPage = ExpectPdf(viewer.CurrentPdf, "sheet 1");
    session.SaveScreenshot("viewer");

    if (upload.SheetCount > 1)
    {
      session.Click(session.Find<Button>("NextPageButton"));
      await session.WaitForAsync(() => viewer.CurrentIndex == 1 && !viewer.IsLoading, "sheet 2 after Next", ct);
      LiveSession.Expect(session.ShownPage() == DocumentViewModel.DescribePage(1, upload.SheetCount), "Next shows sheet 2.");
      byte[] secondPage = ExpectPdf(viewer.CurrentPdf, "sheet 2");
      LiveSession.Expect(!firstPage.AsSpan().SequenceEqual(secondPage), "Sheets 1 and 2 are different PDFs.");
    }

    // DOCK-1: Escape goes back to the search tab and keeps the document's tab open.
    session.PressKey(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
    await session.WaitForAsync(() => session.ViewModel.Documents.IsSearchActive && IsShown(session, "ResultsPanel"), "Escape to show the search tab", ct);
    LiveSession.Expect(session.ViewModel.Documents.Documents.Contains(viewer), "The bundle's tab stays open after Escape.");
    LiveSession.Expect(session.Find<ListBox>("ResultsList").ItemCount == 1, "The result is still there after going back to the search.");
  }

  private static bool IsShown(LiveSession session, string name)
  {
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    return session.Window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);
  }

  private static byte[] ExpectPdf(byte[]? pdf, string what)
  {
    LiveSession.Expect(pdf is { Length: > 4 } && Encoding.ASCII.GetString(pdf, 0, 4) == "%PDF", $"The viewer got a PDF for {what}.");
    return pdf!; // Checked by the Expect above.
  }
}