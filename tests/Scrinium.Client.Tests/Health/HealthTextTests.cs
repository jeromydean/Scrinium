using Scrinium.Client.Health;

namespace Scrinium.Client.Tests.Health;

public sealed class HealthTextTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);

  [Fact]
  public void Since_Today_ShowsTheTimeOnly()
  {
    Assert.Equal("since 13:02", HealthText.Since(new DateTime(2026, 12, 23, 13, 2, 0, DateTimeKind.Utc), Now, TimeZoneInfo.Utc));
  }

  [Fact]
  public void Since_AnotherDay_ShowsTheDayToo()
  {
    Assert.Equal("since 21 Dec 09:30", HealthText.Since(new DateTime(2026, 12, 21, 9, 30, 0, DateTimeKind.Utc), Now, TimeZoneInfo.Utc));
  }

  [Fact]
  public void Since_InTheZone_UsesItsClock()
  {
    TimeZoneInfo berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    Assert.Equal("since 14:02", HealthText.Since(new DateTime(2026, 12, 23, 13, 2, 0, DateTimeKind.Utc), Now, berlin));
  }

  [Fact]
  public void Since_NoTime_Null()
  {
    Assert.Null(HealthText.Since(null, Now, TimeZoneInfo.Utc));
  }

  [Theory]
  [InlineData(1, "just now")]
  [InlineData(42, "42 s ago")]
  [InlineData(180, "3 min ago")]
  [InlineData(7200, "2 h ago")]
  [InlineData(4 * 86400, "4 days ago")]
  public void Ago_Age_SaysHowLongAgo(int seconds, string expected)
  {
    Assert.Equal(expected, HealthText.Ago(Now.UtcDateTime.AddSeconds(-seconds), Now));
  }

  [Theory]
  [InlineData(0.84, "0.8 s")]
  [InlineData(42, "42 s")]
  [InlineData(210, "3.5 min")]
  [InlineData(4320, "1.2 h")]
  public void Seconds_Value_ShortText(double seconds, string expected)
  {
    Assert.Equal(expected, HealthText.Seconds(seconds));
  }

  [Theory]
  [InlineData("ocr", "OCR")]
  [InlineData("convert", "Convert")]
  [InlineData("", "")]
  public void Stage_Name_Capitalized(string stage, string expected)
  {
    Assert.Equal(expected, HealthText.Stage(stage));
  }

  [Theory]
  [InlineData(1, "1 problem")]
  [InlineData(3, "3 problems")]
  public void Problems_Count_Pluralized(int count, string expected)
  {
    Assert.Equal(expected, HealthText.Problems(count));
  }

  [Theory]
  [InlineData("start-rebuild", "Rebuild the index")]
  [InlineData("retry-dead-letters", "Retry all")]
  [InlineData("open-processing", "Open failed uploads")]
  [InlineData("open-search-index", "Open Search index")]
  [InlineData("open-services", "Show services")]
  [InlineData("none", null)]
  public void Action_Code_ButtonText(string action, string? expected)
  {
    Assert.Equal(expected, HealthText.Action(action));
  }

  [Theory]
  [InlineData("live", "Running")]
  [InlineData("silent", "Not answering")]
  [InlineData("stopped", "Stopped")]
  public void State_Name_PlainWords(string state, string expected)
  {
    Assert.Equal(expected, HealthText.State(state));
  }

  [Fact]
  public void IanaId_WindowsZone_ConvertsToIana()
  {
    TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");

    Assert.Equal("Europe/Berlin", HealthText.IanaId(zone));
  }

  [Fact]
  public void IanaId_CustomZone_FallsBackToUtc()
  {
    TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone("Nowhere", TimeSpan.FromHours(3), "Nowhere", "Nowhere");

    Assert.Equal("UTC", HealthText.IanaId(zone));
  }
}