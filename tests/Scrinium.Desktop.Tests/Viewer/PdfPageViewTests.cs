using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Tests.Viewer;

public class PdfPageViewTests
{
  [Fact]
  public void IsAllowedNavigation_TheViewerPage_IsAllowed()
  {
    Assert.True(PdfPageView.IsAllowedNavigation(PdfPageView.ViewerUri));
    Assert.True(PdfPageView.IsAllowedNavigation(new Uri("about:blank")));
  }

  [Theory]
  [InlineData("https://example.com/")]
  [InlineData("http://localhost:5233/api/search")]
  [InlineData("file:///C:/Windows/win.ini")]
  [InlineData("javascript:alert(1)")]
  [InlineData("data:text/html,hello")]
  public void IsAllowedNavigation_AnythingElse_IsCancelled(string uri)
  {
    Assert.False(PdfPageView.IsAllowedNavigation(new Uri(uri)));
  }

  [Fact]
  public void IsAllowedNavigation_Null_IsCancelled()
  {
    Assert.False(PdfPageView.IsAllowedNavigation(null));
  }

  [Fact]
  public void ViewerUri_Always_PointsAtTheShippedViewerPage()
  {
    Assert.True(PdfPageView.ViewerUri.IsFile);
    Assert.True(File.Exists(PdfPageView.ViewerUri.LocalPath));
    string pdfjs = Path.Combine(Path.GetDirectoryName(PdfPageView.ViewerUri.LocalPath)!, "pdfjs"); // GetDirectoryName of a file path is never null.
    Assert.True(File.Exists(Path.Combine(pdfjs, "pdf.mjs")));
    Assert.True(File.Exists(Path.Combine(pdfjs, "pdf.worker.mjs")));
    Assert.True(File.Exists(Path.Combine(pdfjs, "LICENSE")));
  }
}