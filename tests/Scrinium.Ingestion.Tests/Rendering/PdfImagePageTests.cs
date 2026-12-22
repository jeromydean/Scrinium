using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Ingestion.Tests.Rendering;

public class PdfImagePageTests
{
  private static readonly int[] ThreePages = [0, 1, 2];

  [Fact]
  public void CreateDocument_ThreePages_GivesAPdfOfThreePagesOfTheGivenSizesEachShowingItsImage()
  {
    SKColor[] colors = [SKColors.Red, SKColors.Lime, SKColors.Blue];
    (double Width, double Height)[] sizes = [(100, 200), (300, 150), (595, 842)];
    List<PdfImagePageSpec> pages = [.. colors.Select((color, i) => new PdfImagePageSpec(SolidJpeg(color), sizes[i].Width, sizes[i].Height))];

    byte[] pdf = PdfImagePage.CreateDocument(pages);

    using (PdfPageRenderer renderer = PdfPageRenderer.Open(pdf))
    {
      Assert.Equal(3, renderer.PageCount);
      List<(int SourceIndex, byte[] Jpeg)> images = renderer.RenderImages(ThreePages, 200, 90).ToList();
      for (int i = 0; i < 3; i++)
      {
        using (SKBitmap bitmap = SKBitmap.Decode(images[i].Jpeg))
        {
          // The rendered page keeps the page's aspect ratio, and its middle shows the page's own image.
          Assert.Equal(sizes[i].Width / sizes[i].Height, (double)bitmap.Width / bitmap.Height, 1);
          SKColor middle = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
          Assert.InRange(middle.Red, colors[i].Red - 30, colors[i].Red + 30);
          Assert.InRange(middle.Green, colors[i].Green - 30, colors[i].Green + 30);
          Assert.InRange(middle.Blue, colors[i].Blue - 30, colors[i].Blue + 30);
        }
      }
    }
  }

  [Fact]
  public void CreateDocument_NoPages_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => PdfImagePage.CreateDocument([]));
  }

  [Fact]
  public void CreateDocument_NullPages_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PdfImagePage.CreateDocument(null!)); // null! tests the guard.
  }

  [Fact]
  public void CreateDocument_PageWithZeroWidth_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => PdfImagePage.CreateDocument([new PdfImagePageSpec(SolidJpeg(SKColors.Red), 0, 100)]));
  }

  private static PdfImage SolidJpeg(SKColor color)
  {
    using (SKBitmap bitmap = new(40, 40))
    {
      bitmap.Erase(color);
      using (SKData data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95))
      {
        return new PdfImage(40, 40, "/DeviceRGB", 8, PdfImage.DctDecode, data.ToArray());
      }
    }
  }
}