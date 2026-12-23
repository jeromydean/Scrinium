using Scrinium.Client.Status;

namespace Scrinium.Client.Tests.Status;

public class SessionTimeTextTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 22, 14, 0, 0, TimeSpan.Zero);

  [Theory]
  [InlineData(112 * 60, "Session ends in 1 h 52 min if idle")]
  [InlineData(120 * 60, "Session ends in 2 h if idle")]
  [InlineData(120 * 60 + 59, "Session ends in 2 h if idle")]
  [InlineData(52 * 60 + 30, "Session ends in 52 min if idle")]
  [InlineData(60, "Session ends in 1 min if idle")]
  [InlineData(59, SessionTimeText.UnderAMinute)]
  [InlineData(1, SessionTimeText.UnderAMinute)]
  public void For_TimeLeft_RoundsDownToWholeMinutes(int secondsLeft, string expected)
  {
    Assert.Equal(expected, SessionTimeText.For(Now.AddSeconds(secondsLeft), Now));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-30)]
  public void For_EndPassed_ReturnsNull(int secondsLeft)
  {
    Assert.Null(SessionTimeText.For(Now.AddSeconds(secondsLeft), Now));
  }

  [Fact]
  public void For_UnknownEnd_ReturnsNull()
  {
    Assert.Null(SessionTimeText.For(null, Now));
  }
}