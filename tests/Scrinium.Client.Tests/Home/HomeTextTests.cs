using Scrinium.Client.Api;
using Scrinium.Client.Home;

namespace Scrinium.Client.Tests.Home;

public sealed class HomeTextTests
{
  [Theory]
  [InlineData(4, "Good evening, Alex")]
  [InlineData(5, "Good morning, Alex")]
  [InlineData(12, "Good afternoon, Alex")]
  [InlineData(18, "Good evening, Alex")]
  public void Greeting_Hour_FitsTheTimeOfDay(int hour, string expected) => Assert.Equal(expected, HomeText.Greeting(hour, "Alex"));

  [Fact]
  public void Greeting_UnknownName_LeavesItOut() => Assert.Equal("Good morning", HomeText.Greeting(9, null));

  [Fact]
  public void Stage_PagesCounted_ShowsThem() =>
    Assert.Equal("OCR 14 / 38", HomeText.Stage(HomeUploads.Running("a.tiff") with { Progress = new UploadProgress(14, 38) }));

  [Fact]
  public void Stage_NoPages_NamesTheStep() => Assert.Equal("Reading text (OCR)", HomeText.Stage(HomeUploads.Running("a.tiff")));

  [Fact]
  public void Fraction_StagesAndPages_CountsBoth()
  {
    // One of four stages done, the second at 14 of 28.
    Assert.Equal(0.375, HomeText.Fraction(HomeUploads.Running("a.tiff") with { Progress = new UploadProgress(14, 28) }));
    Assert.Equal(0.375, HomeText.Fraction(HomeUploads.Running("a.tiff")));
    Assert.Equal(0, HomeText.Fraction(HomeUploads.Running("a.tiff") with { Stages = [] }));
    Assert.Equal(1, HomeText.Fraction(HomeUploads.Ready("a.tiff")));
  }
}