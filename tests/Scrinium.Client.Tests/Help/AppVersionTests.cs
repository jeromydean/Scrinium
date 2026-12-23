using Scrinium.Client.Help;

namespace Scrinium.Client.Tests.Help;

public sealed class AppVersionTests
{
  [Theory]
  [InlineData("1.0.0", "1.0.0")]
  [InlineData("1.0.0+f34d39d0a1b2c3", "1.0.0 (f34d39d)")]
  [InlineData("2.1.0-beta+abc", "2.1.0-beta (abc)")]
  [InlineData("1.0.0+", "1.0.0")]
  [InlineData(null, "unknown")]
  [InlineData(" ", "unknown")]
  public void Describe_InformationalVersion_ReturnsTheVersionAndShortRevision(string? informational, string expected)
  {
    Assert.Equal(expected, AppVersion.Describe(informational));
  }

  [Fact]
  public void Of_ClientAssembly_StartsWithItsVersion()
  {
    Assert.StartsWith("1.0.0", AppVersion.Of(typeof(AppVersion).Assembly), StringComparison.Ordinal);
  }

  [Fact]
  public void Of_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => AppVersion.Of(null!)); // null! tests the guard.
  }
}