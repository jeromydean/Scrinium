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
    Assert.True(File.Exists(Path.Combine(pdfjs, "wasm", "openjpeg.wasm")));
    Assert.True(File.Exists(Path.Combine(pdfjs, "wasm", "jbig2.wasm")));
    Assert.True(File.Exists(Path.Combine(pdfjs, "cmaps", "UniJIS-UCS2-H.bcmap")));
    Assert.True(File.Exists(Path.Combine(pdfjs, "standard_fonts", "FoxitSymbol.pfb")));
  }

  [Fact]
  public void ShippedStandardFonts_Always_ExcludeGplLiberationFonts()
  {
    string standardFonts = Path.Combine(Path.GetDirectoryName(PdfPageView.ViewerUri.LocalPath)!, "pdfjs", "standard_fonts"); // GetDirectoryName of a file path is never null.

    Assert.True(File.Exists(Path.Combine(standardFonts, "FoxitSymbol.pfb")));
    Assert.Empty(Directory.GetFiles(standardFonts, "LiberationSans-*"));
    Assert.False(File.Exists(Path.Combine(standardFonts, "LICENSE_LIBERATION")));
  }

  [Fact]
  public void ViewerPage_ContentSecurityPolicy_AllowsWebAssemblyButNoNetwork()
  {
    string html = File.ReadAllText(PdfPageView.ViewerUri.LocalPath);
    int start = html.IndexOf("Content-Security-Policy\" content=\"", StringComparison.Ordinal);
    Assert.True(start >= 0);
    start += "Content-Security-Policy\" content=\"".Length;
    string policy = html[start..html.IndexOf('"', start)];

    Assert.StartsWith("default-src 'none';", policy, StringComparison.Ordinal);
    Assert.Contains("script-src 'self' blob: 'wasm-unsafe-eval';", policy, StringComparison.Ordinal);
    Assert.DoesNotContain("'unsafe-eval'", policy.Replace("'wasm-unsafe-eval'", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    Assert.DoesNotContain("connect-src", policy, StringComparison.Ordinal);
    Assert.DoesNotContain("http:", policy, StringComparison.Ordinal);
    Assert.DoesNotContain("https:", policy, StringComparison.Ordinal);
  }

  [Fact]
  public async Task ReadAssetAsync_ShippedFile_ReturnsItsBytes()
  {
    string pdfjs = Path.Combine(Path.GetDirectoryName(PdfPageView.ViewerUri.LocalPath)!, "pdfjs"); // GetDirectoryName of a file path is never null.
    PdfAssetRequest request = new(1, "wasmUrl", "openjpeg.wasm");

    byte[]? data = await PdfPageView.ReadAssetAsync(pdfjs, request, TestContext.Current.CancellationToken);

    Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(pdfjs, "wasm", "openjpeg.wasm"), TestContext.Current.CancellationToken), data);
  }

  [Fact]
  public async Task ReadAssetAsync_MissingFile_ReturnsNull()
  {
    using TempDirectory temp = new();
    PdfAssetRequest request = new(1, "cMapUrl", "Missing-H.bcmap");

    Assert.Null(await PdfPageView.ReadAssetAsync(temp.Path, request, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReadAssetAsync_FileAtTheLimit_ReturnsIt()
  {
    using TempDirectory temp = new();
    temp.CreateFile("wasm", "big.wasm", PdfAssetRequest.MaxBytes);

    byte[]? data = await PdfPageView.ReadAssetAsync(temp.Path, new PdfAssetRequest(1, "wasmUrl", "big.wasm"), TestContext.Current.CancellationToken);

    Assert.NotNull(data);
    Assert.Equal(PdfAssetRequest.MaxBytes, data.LongLength);
  }

  [Fact]
  public async Task ReadAssetAsync_FileOverTheLimit_ReturnsNull()
  {
    using TempDirectory temp = new();
    temp.CreateFile("wasm", "huge.wasm", PdfAssetRequest.MaxBytes + 1);

    Assert.Null(await PdfPageView.ReadAssetAsync(temp.Path, new PdfAssetRequest(1, "wasmUrl", "huge.wasm"), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReadAssetAsync_NullRequest_ThrowsArgumentNullException()
  {
    await Assert.ThrowsAsync<ArgumentNullException>(() => PdfPageView.ReadAssetAsync("pdfjs", null!, TestContext.Current.CancellationToken)); // null! tests the guard.
  }

  private sealed class TempDirectory : IDisposable
  {
    public TempDirectory()
    {
      Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scrinium-assets-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void CreateFile(string folder, string name, long length)
    {
      string directory = System.IO.Path.Combine(Path, folder);
      Directory.CreateDirectory(directory);
      string path = System.IO.Path.Combine(directory, name);
      using FileStream stream = File.Create(path);
      stream.SetLength(length);
    }

    public void Dispose() => Directory.Delete(Path, recursive: true);
  }
}