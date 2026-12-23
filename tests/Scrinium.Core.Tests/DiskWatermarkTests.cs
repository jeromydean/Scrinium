using Scrinium.Core.Health;

namespace Scrinium.Core.Tests;

public sealed class DiskWatermarkTests
{
  private const long Gb = 1L << 30;

  [Theory]
  [InlineData("85%", 85.0, null)]
  [InlineData("0.9", 90.0, null)]
  [InlineData("500mb", null, 500L << 20)]
  [InlineData("10GB", null, 10L << 30)]
  [InlineData(" 1.5gb ", null, 3L << 29)]
  public void Parse_Setting_ReadsShareOrAmount(string value, double? percent, long? free)
  {
    DiskWatermark? watermark = DiskWatermark.Parse(value);

    Assert.Equal(new DiskWatermark(percent, free), watermark);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("lots")]
  [InlineData("2.5")]
  public void Parse_Unreadable_IsNull(string? value)
  {
    Assert.Null(DiskWatermark.Parse(value));
  }

  [Theory]
  [InlineData(84, 16, false)]
  [InlineData(85, 15, true)]
  public void IsReachedBy_Percent_AtTheShare(long used, long free, bool expected)
  {
    Assert.Equal(expected, DiskWatermark.Percent(85).IsReachedBy(used * Gb, free * Gb));
  }

  [Theory]
  [InlineData(11, false)]
  [InlineData(10, true)]
  public void IsReachedBy_FreeAmount_AtOrBelowIt(long free, bool expected)
  {
    Assert.Equal(expected, DiskWatermark.Free(10 * Gb).IsReachedBy(500 * Gb, free * Gb));
  }

  [Fact]
  public void IsReachedBy_EmptyDisk_IsNotReached()
  {
    Assert.False(DiskWatermark.Percent(85).IsReachedBy(0, 0));
  }

  [Theory]
  [InlineData(80, DiskLevel.Fine)]
  [InlineData(85, DiskLevel.Low)]
  [InlineData(90, DiskLevel.High)]
  [InlineData(97, DiskLevel.FloodStage)]
  public void LevelOf_Defaults_HighestReached(long usedPercent, DiskLevel expected)
  {
    Assert.Equal(expected, DiskWatermarks.Default.LevelOf(usedPercent, 100 - usedPercent));
  }

  [Fact]
  public void ToString_PercentAndAmount_ForAdmins()
  {
    Assert.Equal(("85%", "10 GB free"), (DiskWatermark.Percent(85).ToString(), DiskWatermark.Free(10 * Gb).ToString()));
  }
}