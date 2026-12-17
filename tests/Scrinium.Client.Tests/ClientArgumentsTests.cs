namespace Scrinium.Client.Tests;

public class ClientArgumentsTests
{
  [Fact]
  public void Parse_NoArguments_ReturnsDefaultApiUrl()
  {
    Assert.Equal(new Uri("http://localhost:5233/"), ClientArguments.Parse([]));
  }

  [Theory]
  [InlineData("http://localhost:5000", "http://localhost:5000/")]
  [InlineData("https://scrinium.example/api-root/", "https://scrinium.example/api-root/")]
  public void Parse_ApiUrlOption_ReturnsItWithTrailingSlash(string value, string expected)
  {
    Assert.Equal(new Uri(expected), ClientArguments.Parse(["--other", "--api-url", value]));
  }

  [Fact]
  public void Parse_ApiUrlLastWithoutValue_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => ClientArguments.Parse(["--api-url"]));
  }

  [Fact]
  public void Parse_ApiUrlBlankValue_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => ClientArguments.Parse(["--api-url", " "]));
  }

  [Theory]
  [InlineData("localhost:5233/relative")]
  [InlineData("/relative")]
  [InlineData("ftp://localhost/")]
  public void Parse_ApiUrlNotAbsoluteHttp_ThrowsArgumentException(string value)
  {
    Assert.Throws<ArgumentException>(() => ClientArguments.Parse(["--api-url", value]));
  }

  [Fact]
  public void Parse_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => ClientArguments.Parse(null!)); // null! tests the guard.
  }
}