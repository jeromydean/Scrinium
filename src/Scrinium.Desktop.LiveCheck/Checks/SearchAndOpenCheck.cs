using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Scrinium.Client;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-2, UI-3 and SEARCH-2: the upload is found as one row (one hit per bundle, "Page 1 · file name · Uploaded day") by typing in the search box, opens in the viewer by
/// double-click at page 1 with real page PDFs, flips with Next, and "Back to results" keeps the results.
/// </summary>
public sealed class SearchAndOpenCheck : ILiveCheck
{
  public string Name => "search-and-open";

  public string Description => "search finds the upload, double-click opens it, Next flips, Back to results keeps the list";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveUpload upload = session.Upload;
    ViewerViewModel viewer = session.ViewModel.Viewer;

    await session.SearchForUploadAsync(ct);
    LiveSession.Expect(session.Find<ListBox>("ResultsList").ItemCount == 1, "The results list shows one row for the bundle.");
    // UI-17: without a title in the file's metadata, the row's title names the document and the file.
    string expectedRowTitle = string.Format(CultureInfo.InvariantCulture, "Document {0} · {1}", upload.DocumentNumber, upload.FileName);
    LiveSession.Expect(session.ViewModel.Search.Results[0].Title == expectedRowTitle, $"The row's title reads '{expectedRowTitle}'.");
    string expectedDetail = "Page 1 · Uploaded ";
    LiveSession.Expect(session.ViewModel.Search.Results[0].Detail.StartsWith(expectedDetail, StringComparison.Ordinal), $"The row's detail starts with '{expectedDetail}'.");
    session.SaveScreenshot("search-results");

    await session.OpenUploadAsync(ct);
    string expectedTitle = DocumentTitle.For(upload.DocumentNumber);
    LiveSession.Expect(session.Find<TextBlock>("ViewerTitleText").Text == expectedTitle, $"The viewer's title is '{expectedTitle}'.");
    string expectedLabel = ViewerViewModel.DescribePage(0, upload.SheetCount);
    LiveSession.Expect(session.Find<TextBlock>("PageLabelText").Text == expectedLabel, $"The page label reads '{expectedLabel}'.");
    LiveSession.Expect(!session.Find<TextBlock>("ViewerErrorText").IsVisible, "No page error is shown (got: " + viewer.PageError + ").");
    byte[] firstPage = ExpectPdf(viewer.CurrentPdf, "page 1");
    session.SaveScreenshot("viewer");

    if (upload.SheetCount > 1)
    {
      session.Click(session.Find<Button>("NextPageButton"));
      await session.WaitForAsync(() => viewer.CurrentIndex == 1 && !viewer.IsLoading, "page 2 after Next", ct);
      LiveSession.Expect(session.Find<TextBlock>("PageLabelText").Text == ViewerViewModel.DescribePage(1, upload.SheetCount), "Next shows page 2.");
      byte[] secondPage = ExpectPdf(viewer.CurrentPdf, "page 2");
      LiveSession.Expect(!firstPage.AsSpan().SequenceEqual(secondPage), "Pages 1 and 2 are different PDFs.");
    }

    session.Click(session.Find<Button>("BackToResultsButton"));
    LiveSession.Expect(!viewer.IsOpen && session.Find<DockPanel>("ResultsPanel").IsVisible, "Back to results closes the viewer.");
    LiveSession.Expect(session.Find<ListBox>("ResultsList").ItemCount == 1, "The result is still there after closing the viewer.");
  }

  private static byte[] ExpectPdf(byte[]? pdf, string what)
  {
    LiveSession.Expect(pdf is { Length: > 4 } && Encoding.ASCII.GetString(pdf, 0, 4) == "%PDF", $"The viewer got a PDF for {what}.");
    return pdf!; // Checked by the Expect above.
  }
}