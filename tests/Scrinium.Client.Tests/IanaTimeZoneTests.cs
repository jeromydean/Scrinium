namespace Scrinium.Client.Tests;

public class IanaTimeZoneTests
{
  [Fact]
  public void IdOf_IanaZone_ItsOwnId()
  {
    TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    Assert.Equal("Europe/Berlin", IanaTimeZone.IdOf(zone));
  }

  [Fact]
  public void IdOf_WindowsZone_ConvertedToIana()
  {
    TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");

    Assert.Equal("Europe/Berlin", IanaTimeZone.IdOf(zone));
  }

  [Fact]
  public void IdOf_Utc_IsUtc()
  {
    string? id = IanaTimeZone.IdOf(TimeZoneInfo.Utc);

    Assert.NotNull(id);
    Assert.True(IanaTimeZone.IsUtc(id));
  }

  [Fact]
  public void IdOf_CustomZoneWithoutIanaId_Null()
  {
    TimeZoneInfo custom = TimeZoneInfo.CreateCustomTimeZone("Scrinium Test Time", TimeSpan.FromHours(3), "Test", "Test");

    Assert.Null(IanaTimeZone.IdOf(custom));
  }

  [Theory]
  [InlineData("UTC", true)]
  [InlineData("Etc/UTC", true)]
  [InlineData("Europe/London", false)]
  public void IsUtc_Id_TellsUtc(string id, bool expected)
  {
    Assert.Equal(expected, IanaTimeZone.IsUtc(id));
  }

  [Fact]
  public void IdOf_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => IanaTimeZone.IdOf(null!)); // null! tests the guard.
  }
}