using Scrinium.Ingestion.Rendering;
using SkiaSharp;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class SyntheticScanTests
{
  private const string RunId = "0123456789abcdef0123456789abcdef";

  [Fact]
  public void WordFor_RunId_SpellsTheFirstTenHexDigitsInUnambiguousLetters()
  {
    Assert.Equal("scanwordabcdefghkm", SyntheticScan.WordFor(RunId));
  }

  [Fact]
  public void WordFor_DifferentRunIds_GiveDifferentWords()
  {
    Assert.NotEqual(SyntheticScan.WordFor(RunId), SyntheticScan.WordFor("f" + RunId[1..]));
  }

  [Fact]
  public void WordFor_UpperCaseHex_GivesTheSameWord()
  {
    Assert.Equal(SyntheticScan.WordFor(RunId), SyntheticScan.WordFor(RunId.ToUpperInvariant()));
  }

  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("012345678")]
  [InlineData("01234x6789abc")]
  public void WordFor_BadRunId_ThrowsArgumentException(string runId)
  {
    Assert.ThrowsAny<ArgumentException>(() => SyntheticScan.WordFor(runId));
  }

  [Fact]
  public void FileNameFor_RunId_KeepsAHyphenAfterTheIdAndHasNotTheWord()
  {
    string fileName = SyntheticScan.FileNameFor(RunId);

    Assert.Equal("scrinium-live-" + RunId + "-scan.png", fileName);
    Assert.DoesNotContain(SyntheticScan.WordFor(RunId), fileName, StringComparison.Ordinal);
  }

  [Fact]
  public void LinesFor_RunId_HoldTheWordOnce()
  {
    string word = SyntheticScan.WordFor(RunId);

    Assert.Single(SyntheticScan.LinesFor(RunId), line => line.Contains(word, StringComparison.Ordinal));
  }

  [Fact]
  public void Png_RunId_IsAnA4PictureAt200Dpi()
  {
    byte[] png = SyntheticScan.Png(RunId);

    Assert.Equal([0x89, 0x50, 0x4E, 0x47], png[..4]);
    using (SKBitmap bitmap = SKBitmap.Decode(png))
    {
      Assert.Equal((SyntheticScan.Width, SyntheticScan.Height), (bitmap.Width, bitmap.Height));
      Assert.Equal(SKColors.White, bitmap.GetPixel(10, 10));
    }
  }

  [Fact]
  public void Png_RunId_RecordsItsResolutionForTheSplitter()
  {
    ImageHeader header = ImageHeader.ReadPng(SyntheticScan.Png(RunId));

    Assert.Equal(SyntheticScan.Dpi, header.DpiX ?? 0, 0.1);
    Assert.Equal(SyntheticScan.Dpi, header.DpiY ?? 0, 0.1);
  }

  [Fact]
  public void TiltedPng_RunId_IsAnA4PictureWithDarkCorners()
  {
    byte[] png = SyntheticScan.TiltedPng(RunId);

    Assert.Equal(SyntheticScan.Dpi, ImageHeader.ReadPng(png).DpiX ?? 0, 0.1);
    using (SKBitmap bitmap = SKBitmap.Decode(png))
    {
      Assert.Equal((SyntheticScan.Width, SyntheticScan.Height), (bitmap.Width, bitmap.Height));
      Assert.Equal(new SKColor(1, 38, 82), bitmap.GetPixel(5, 5));
      Assert.Equal(SKColors.White, bitmap.GetPixel(SyntheticScan.Width / 2, SyntheticScan.Height / 2));
    }
  }

  [Fact]
  public void WithResolution_NotAPng_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => SyntheticScan.WithResolution(new byte[40], 200));
  }
}