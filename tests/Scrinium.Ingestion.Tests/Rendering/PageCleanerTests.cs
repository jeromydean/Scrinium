using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

public sealed class PageCleanerTests
{
  [Fact]
  public void FillDarkCorners_DarkCorner_BecomesWhiteAndTheRestStays()
  {
    GrayImage page = TextImages.WithBox(TextImages.Flat(100, 100, 230), 0, 0, 30, 20, 32);

    GrayImage filled = PageCleaner.FillDarkCorners(page);

    Assert.Equal(255, TextImages.At(filled, 5, 5));
    Assert.Equal(255, TextImages.At(filled, 29, 19));
    Assert.Equal(230, TextImages.At(filled, 31, 5));
  }

  [Fact]
  public void FillDarkCorners_DarkBarTouchingOneEdge_Stays()
  {
    // A title bar that runs off the side of the page is content.
    GrayImage page = TextImages.WithBox(TextImages.Flat(100, 100, 255), 0, 40, 60, 50, 32);

    Assert.Equal(page.Pixels, PageCleaner.FillDarkCorners(page).Pixels);
  }

  [Fact]
  public void FillDarkCorners_LightCorner_Stays()
  {
    GrayImage page = TextImages.Flat(20, 20, 128);

    Assert.Equal(page.Pixels, PageCleaner.FillDarkCorners(page).Pixels);
  }

  [Theory]
  [InlineData(0, 255)]
  [InlineData(150, 220)]
  [InlineData(40, 130)]
  [InlineData(170, 210)]
  public void Clean_InkOnAnyPaper_IsBlackOnWhite(byte ink, byte paper)
  {
    GrayImage page = TextImages.WithBox(TextImages.Flat(400, 400, paper), 200, 200, 206, 220, ink);

    GrayImage clean = PageCleaner.Clean(page);

    Assert.Equal(6 * 20, clean.Pixels.Count(p => p == 0));
    Assert.Equal((400 * 400) - (6 * 20), clean.Pixels.Count(p => p == 255));
    Assert.Equal(0, TextImages.At(clean, 203, 210));
  }

  [Fact]
  public void Binarize_SolidDarkBar_StaysSolid()
  {
    // Compared only with its surroundings, the middle of a wide bar would turn white.
    GrayImage page = TextImages.WithBox(TextImages.Flat(400, 400, 255), 50, 100, 350, 300, 40);

    Assert.Equal(0, TextImages.At(PageCleaner.Binarize(page), 200, 200));
  }

  [Fact]
  public void Binarize_ImageSmallerThanTheWindow_Works()
  {
    GrayImage page = TextImages.WithBox(TextImages.Flat(5, 3, 200), 2, 1, 3, 2, 100);

    GrayImage clean = PageCleaner.Binarize(page);

    Assert.Equal(1, clean.Pixels.Count(p => p == 0));
    Assert.Equal(0, TextImages.At(clean, 2, 1));
  }

  [Fact]
  public void Clean_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PageCleaner.Clean(null!)); // null! tests the guard.
  }
}