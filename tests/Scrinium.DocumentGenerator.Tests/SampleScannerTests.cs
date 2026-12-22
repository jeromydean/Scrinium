using System.Text;
using BitMiracle.LibTiff.Classic;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Scrinium.Core.Ingestion;
using Scrinium.DocumentGenerator.Samples;
using Scrinium.Ingestion.Rendering;
using SkiaSharp;
using SampleFormat = Scrinium.DocumentGenerator.Samples.SampleFormat;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SampleScannerTests
{
  // An A4 page at 300 DPI: the longer side is SampleScanner.LongerSide.
  private const int A4Width = 2480;

  private static readonly Lazy<byte[]> TwoPageText = new(() => SyntheticPdf.CreateTextDocument(
    [
      ["# Delivery Note DN-2025-000001", "Ship to: 1 Test Street", SampleVocabulary.FooterLine],
      ["Second page line", SampleVocabulary.FooterLine],
    ],
    null));

  [Fact]
  public void Scan_Pdf_GivesImageOnlyPagesOfTheSameSize()
  {
    byte[] scan = SampleScanner.Scan(TwoPageText.Value, SampleFormat.Pdf);

    using (PdfDocument text = PdfReader.Open(new MemoryStream(TwoPageText.Value), PdfDocumentOpenMode.Import))
    using (PdfDocument document = PdfReader.Open(new MemoryStream(scan), PdfDocumentOpenMode.Import))
    {
      Assert.Equal(2, document.PageCount);
      for (int i = 0; i < document.PageCount; i++)
      {
        PdfPage page = document.Pages[i];
        string content = Encoding.ASCII.GetString(page.Contents.CreateSingleContent().Stream.UnfilteredValue);
        PdfDictionary xObjects = page.Resources.Elements.GetDictionary("/XObject") ?? throw new InvalidOperationException("The page has no images.");

        Assert.Equal(text.Pages[i].Width.Point, page.Width.Point, tolerance: 0.5);
        Assert.Equal(text.Pages[i].Height.Point, page.Height.Point, tolerance: 0.5);
        Assert.DoesNotContain("Tj", content, StringComparison.Ordinal);
        Assert.DoesNotContain("TJ", content, StringComparison.Ordinal);
        PdfDictionary image = Assert.IsType<PdfDictionary>(Assert.Single(xObjects.Elements.Values.Select(Resolve)), exactMatch: false);
        Assert.Equal("/DCTDecode", image.Elements.GetName("/Filter"));
        Assert.Equal("/DeviceGray", image.Elements.GetName("/ColorSpace"));
      }
    }

    Assert.True(FileSignature.Matches(scan, ContentTypes.Pdf));
  }

  [Fact]
  public void Scan_Tiff_GivesOneBitG4FramePerPage()
  {
    byte[] scan = SampleScanner.Scan(TwoPageText.Value, SampleFormat.Tiff);

    using (Tiff tiff = Tiff.ClientOpen("scan", "r", new MemoryStream(scan), new TiffStream()))
    {
      Assert.Equal(2, tiff.NumberOfDirectories());
      for (short frame = 0; frame < 2; frame++)
      {
        Assert.True(tiff.SetDirectory(frame));
        Assert.Equal(Compression.CCITTFAX4, (Compression)tiff.GetField(TiffTag.COMPRESSION)[0].ToInt());
        Assert.Equal(1, tiff.GetField(TiffTag.BITSPERSAMPLE)[0].ToInt());
        Assert.Equal(A4Width, tiff.GetField(TiffTag.IMAGEWIDTH)[0].ToInt(), 1.0);
        Assert.Equal(SampleScanner.LongerSide, tiff.GetField(TiffTag.IMAGELENGTH)[0].ToInt());
      }
    }

    Assert.True(FileSignature.Matches(scan, ContentTypes.Tiff));
  }

  [Theory]
  [InlineData(SampleFormat.Jpeg)]
  [InlineData(SampleFormat.Png)]
  public void Scan_Image_DecodesAtA4Size(SampleFormat format)
  {
    byte[] scan = SampleScanner.Scan(TwoPageText.Value, format);

    using (SKBitmap bitmap = SKBitmap.Decode(scan))
    {
      Assert.Equal(A4Width, bitmap.Width, 1.0);
      Assert.Equal(SampleScanner.LongerSide, bitmap.Height);
    }

    Assert.True(FileSignature.Matches(scan, SampleFormats.ContentType(format)));
  }

  [Fact]
  public void Scan_FormatThatIsNotAScan_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => SampleScanner.Scan(TwoPageText.Value, SampleFormat.Docx));
  }

  [Fact]
  public void Scan_NullPdf_ThrowsArgumentNullException()
  {
    // null! on purpose: the test checks the guard against a caller that ignores the annotations.
    Assert.Throws<ArgumentNullException>(() => SampleScanner.Scan(null!, SampleFormat.Pdf));
  }

  private static PdfItem? Resolve(PdfItem? item) => item is PdfSharp.Pdf.Advanced.PdfReference reference ? reference.Value : item;
}