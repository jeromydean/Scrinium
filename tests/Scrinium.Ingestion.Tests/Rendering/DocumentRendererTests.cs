using Scrinium.Core.Ingestion;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

public sealed class DocumentRendererTests : IDisposable
{
  private readonly DirectoryInfo _output = Directory.CreateTempSubdirectory("scrinium-render-test-");

  [Theory]
  [InlineData("pdf", typeof(PdfPageRenderer))]
  [InlineData("tiff", typeof(TiffPageRenderer))]
  [InlineData("jpeg", typeof(ImagePageRenderer))]
  [InlineData("png", typeof(ImagePageRenderer))]
  public void Open_EachFormat_PicksItsRendererByTheLeadingBytes(string format, Type expected)
  {
    byte[] file = format switch
    {
      "pdf" => TestFiles.Pdf(1),
      "tiff" => TestFiles.Tiff(new TestFiles.TiffFrame(8, 8, Bilevel: true)),
      "jpeg" => TestFiles.Jpeg(8, 8, SKColors.Red),
      _ => TestFiles.Png(8, 8, SKColors.Red),
    };

    using (IPageSource source = DocumentRenderer.Open(file))
    {
      Assert.IsType(expected, source);
    }
  }

  [Theory]
  [InlineData(new byte[] { })]
  [InlineData(new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x00 })]
  [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 })]
  public void Open_UnknownFormat_IsRejected(byte[] file)
  {
    IngestionRejectedException ex = Assert.Throws<IngestionRejectedException>(() => DocumentRenderer.Open(file));

    Assert.Equal(RenderLimits.UnknownFormatMessage, ex.Message);
  }

  [Fact]
  public void Render_AtUpload_WritesEveryPagesThumbnailAndPageButNoPreview()
  {
    RenderManifest manifest = DocumentRenderer.Render(TestFiles.Pdf(3), RenderRequest.AtUpload, _output.FullName);

    Assert.Equal((RenderManifest.Rendered, 3), (manifest.Status, manifest.PageCount));
    Assert.Equal(
      [
        new RenderedPageFiles(0, "0-thumbnail.jpg", "0-page.pdf", null),
        new RenderedPageFiles(1, "1-thumbnail.jpg", "1-page.pdf", null),
        new RenderedPageFiles(2, "2-thumbnail.jpg", "2-page.pdf", null),
      ],
      manifest.Pages);
    Assert.Equal(
      ["0-page.pdf", "0-thumbnail.jpg", "1-page.pdf", "1-thumbnail.jpg", "2-page.pdf", "2-thumbnail.jpg"],
      _output.GetFiles().Select(f => f.Name).Order(StringComparer.Ordinal));
  }

  [Fact]
  public void Render_OnePreview_WritesOnlyThatPagesPreviewAtThePreviewSize()
  {
    RenderRequest request = new([1], [RenditionKind.Preview]);

    RenderManifest manifest = DocumentRenderer.Render(TestFiles.Pdf(3), request, _output.FullName);

    Assert.Equal(3, manifest.PageCount);
    Assert.Equal([new RenderedPageFiles(1, null, null, "1-preview.jpg")], manifest.Pages);
    using (SKBitmap preview = TestFiles.Decode(File.ReadAllBytes(Path.Combine(_output.FullName, "1-preview.jpg"))))
    {
      Assert.Equal(RenderLimits.PreviewSide, Math.Max(preview.Width, preview.Height));
    }
  }

  [Fact]
  public void Render_PagePastTheEnd_IsSkipped()
  {
    RenderManifest manifest = DocumentRenderer.Render(TestFiles.Pdf(1), new RenderRequest([0, 5], [RenditionKind.Thumbnail]), _output.FullName);

    Assert.Equal([0], manifest.Pages.Select(p => p.SourceIndex));
  }

  [Fact]
  public void Render_Png_IsOnePage()
  {
    RenderManifest manifest = DocumentRenderer.Render(TestFiles.Png(30, 20, SKColors.Blue), RenderRequest.AtUpload, _output.FullName);

    Assert.Equal(1, manifest.PageCount);
    Assert.Equal([new RenderedPageFiles(0, "0-thumbnail.jpg", "0-page.pdf", null)], manifest.Pages);
  }

  [Theory]
  [InlineData(0, RenditionKind.Thumbnail, "0-thumbnail.jpg")]
  [InlineData(12, RenditionKind.Preview, "12-preview.jpg")]
  [InlineData(3, RenditionKind.Page, "3-page.pdf")]
  public void FileNameFor_IndexAndKind_NamesTheFile(int index, RenditionKind kind, string expected)
  {
    Assert.Equal(expected, DocumentRenderer.FileNameFor(index, kind));
  }

  public void Dispose() => _output.Delete(recursive: true);
}