using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests;

public class SyntheticPngTests
{
  [Fact]
  public void Create_Size_WritesAValidRgbPngOfThatSize()
  {
    PngImage image = PngStructure.AssertValid(SyntheticPng.Create(150, 212, 173, 216, 230));

    Assert.Equal(150, image.Width);
    Assert.Equal(212, image.Height);
    Assert.Equal(8, image.BitDepth);
    Assert.Equal(2, image.ColorType);
    Assert.Equal(0, image.Interlace);
    Assert.Equal(["IHDR", "IDAT", "IEND"], image.ChunkTypes);
  }

  [Fact]
  public void Create_Size_EveryScanlineIsUnfilteredRgb()
  {
    PngImage image = PngStructure.AssertValid(SyntheticPng.Create(37, 11, 10, 20, 30));

    Assert.Equal(11 * (1 + (37 * 3)), image.Scanlines.Length);
    for (int y = 0; y < image.Height; y++)
    {
      Assert.Equal(0, image.Scanlines[y * (1 + (37 * 3))]);
    }
  }

  [Fact]
  public void Create_Colors_FillsTheCenterAndDrawsADarkerBorder()
  {
    PngImage image = PngStructure.AssertValid(SyntheticPng.Create(20, 30, 200, 100, 50));

    Assert.Equal(((byte)200, (byte)100, (byte)50), image.Pixel(10, 15));
    Assert.Equal(((byte)120, (byte)60, (byte)30), image.Pixel(0, 0));
    Assert.Equal(((byte)120, (byte)60, (byte)30), image.Pixel(19, 29));
    Assert.Equal(((byte)120, (byte)60, (byte)30), image.Pixel(1, 15));
    Assert.Equal(((byte)200, (byte)100, (byte)50), image.Pixel(2, 15));
  }

  [Fact]
  public void Create_OnePixel_IsValidAndAllBorder()
  {
    PngImage image = PngStructure.AssertValid(SyntheticPng.Create(1, 1, 255, 255, 255));

    Assert.Equal((1, 1), (image.Width, image.Height));
    Assert.Equal(((byte)153, (byte)153, (byte)153), image.Pixel(0, 0));
  }

  [Fact]
  public void Create_LargestSize_IsValid()
  {
    PngImage image = PngStructure.AssertValid(SyntheticPng.Create(SyntheticPng.MaxSize, 1, 1, 2, 3));

    Assert.Equal(SyntheticPng.MaxSize, image.Width);
  }

  [Theory]
  [InlineData(0, 10)]
  [InlineData(-1, 10)]
  [InlineData(4097, 10)]
  [InlineData(10, 0)]
  [InlineData(10, -1)]
  [InlineData(10, 4097)]
  public void Create_SizeOutOfRange_ThrowsArgumentOutOfRangeException(int width, int height)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SyntheticPng.Create(width, height, 0, 0, 0));
  }
}