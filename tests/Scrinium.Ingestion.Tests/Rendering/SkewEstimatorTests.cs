using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

public sealed class SkewEstimatorTests
{
  [Theory]
  [InlineData(-40)]
  [InlineData(-20.6)]
  [InlineData(-3)]
  [InlineData(0)]
  [InlineData(3)]
  [InlineData(20.6)]
  [InlineData(40)]
  public void Measure_TiltedLines_FindsTheAngle(double degrees)
  {
    (double measured, double sharpness) = SkewEstimator.Measure(PageCleaner.Clean(TextImages.Page(degrees)));

    Assert.Equal(degrees, measured, 0.3);
    Assert.True(sharpness > PageStraightener.MinSharpness, $"Sharpness {sharpness}.");
  }

  [Theory]
  [InlineData(70, -20)]
  [InlineData(110, 20)]
  [InlineData(200, 20)]
  public void Measure_PageTurnedPast45Degrees_FindsTheRestAfterQuarterTurns(double degrees, double expected)
  {
    (double measured, _) = SkewEstimator.Measure(PageCleaner.Clean(TextImages.Page(degrees)));

    Assert.Equal(expected, measured, 0.3);
  }

  [Fact]
  public void Measure_DarkCorners_GiveTheSameAngle()
  {
    (double measured, _) = SkewEstimator.Measure(PageCleaner.Clean(TextImages.Page(20.6, around: 32)));

    Assert.Equal(20.6, measured, 0.3);
  }

  [Fact]
  public void Measure_BlankPage_IsZeroWithoutSharpness()
  {
    Assert.Equal((0, 0), SkewEstimator.Measure(TextImages.Flat(800, 1000, 255)));
  }

  [Fact]
  public void Measure_PictureWithoutLines_HasLittleSharpness()
  {
    // Overlapping gray boxes of every size: shapes and edges, but no rows.
    Random random = new(5);
    GrayImage picture = TextImages.Flat(800, 1000, 170);
    for (int i = 0; i < 250; i++)
    {
      int left = random.Next(0, 700);
      int top = random.Next(0, 900);
      picture = TextImages.WithBox(picture, left, top, left + random.Next(10, 100), top + random.Next(10, 100), (byte)random.Next(256));
    }

    (_, double sharpness) = SkewEstimator.Measure(PageCleaner.Clean(picture));

    Assert.True(sharpness < PageStraightener.MinSharpness, $"Sharpness {sharpness}.");
  }

  [Fact]
  public void Measure_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SkewEstimator.Measure(null!)); // null! tests the guard.
  }
}