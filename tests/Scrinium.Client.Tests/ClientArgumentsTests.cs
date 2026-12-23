namespace Scrinium.Client.Tests;

public class ClientArgumentsTests
{
  [Fact]
  public void Parse_NoArguments_ReturnsDefaults()
  {
    ClientSettings settings = ClientArguments.Parse([]);

    Assert.Equal(new Uri("http://localhost:5233/"), settings.ApiBaseUrl);
    Assert.Equal(new Uri("http://localhost:8180/realms/scrinium"), settings.Authority);
  }

  [Theory]
  [InlineData("http://localhost:5000", "http://localhost:5000/")]
  [InlineData("https://scrinium.example/api-root/", "https://scrinium.example/api-root/")]
  public void Parse_ApiUrlOption_ReturnsItWithTrailingSlash(string value, string expected)
  {
    Assert.Equal(new Uri(expected), ClientArguments.Parse(["--other", "--api-url", value]).ApiBaseUrl);
  }

  [Theory]
  [InlineData("https://id.example/realms/scrinium")]
  [InlineData("http://localhost:9090/realms/other/")]
  public void Parse_AuthorityOption_ReturnsItAsWritten(string value)
  {
    ClientSettings settings = ClientArguments.Parse(["--authority", value]);

    Assert.Equal(value, settings.Authority.ToString());
    Assert.Equal(ScriniumClientOptions.DefaultApiBaseUrl, settings.ApiBaseUrl);
  }

  [Fact]
  public void Parse_NoHidePlannedFlag_ShowsPlannedParts()
  {
    Assert.False(ClientArguments.Parse(["--api-url", "https://api.example"]).HidePlanned);
  }

  [Theory]
  [InlineData("--hide-planned")]
  [InlineData("--HIDE-PLANNED")]
  public void Parse_HidePlannedFlag_HidesPlannedParts(string flag)
  {
    ClientSettings settings = ClientArguments.Parse(["--api-url", "https://api.example", flag]);

    Assert.True(settings.HidePlanned);
    Assert.Equal(new Uri("https://api.example/"), settings.ApiBaseUrl);
  }

  [Fact]
  public void Parse_UserGuideUrlOption_ReturnsIt()
  {
    Assert.Equal(new Uri("https://docs.example/guide"), ClientArguments.Parse(["--user-guide-url", "https://docs.example/guide"]).UserGuideUrl);
  }

  [Fact]
  public void Parse_NoUserGuideUrlOption_LeavesItUnset()
  {
    Assert.Null(ClientArguments.Parse([]).UserGuideUrl);
  }

  [Fact]
  public void Parse_WithDefaults_OptionsOverrideThemAndTheRestAreKept()
  {
    ClientSettings fromFile = new(new Uri("https://file-api.example/"), new Uri("https://file-id.example/realms/x"), HidePlanned: false, new Uri("https://file-docs.example/"));

    ClientSettings settings = ClientArguments.Parse(["--api-url", "https://cli-api.example", "--hide-planned"], fromFile);

    Assert.Equal(new Uri("https://cli-api.example/"), settings.ApiBaseUrl);
    Assert.Equal(fromFile.Authority, settings.Authority);
    Assert.True(settings.HidePlanned);
    Assert.Equal(fromFile.UserGuideUrl, settings.UserGuideUrl);
  }

  [Fact]
  public void Parse_DefaultsHidePlannedWithoutTheFlag_KeepsHiding()
  {
    Assert.True(ClientArguments.Parse([], ClientSettings.Default with { HidePlanned = true }).HidePlanned);
  }

  [Fact]
  public void Parse_NullDefaults_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => ClientArguments.Parse([], null!)); // null! tests the guard.
  }

  [Fact]
  public void Parse_BothOptions_ReturnsBoth()
  {
    ClientSettings settings = ClientArguments.Parse(["--authority", "https://id.example/realms/x", "--api-url", "https://api.example"]);

    Assert.Equal(new Uri("https://api.example/"), settings.ApiBaseUrl);
    Assert.Equal(new Uri("https://id.example/realms/x"), settings.Authority);
  }

  [Theory]
  [InlineData("--api-url")]
  [InlineData("--authority")]
  [InlineData("--user-guide-url")]
  public void Parse_OptionLastWithoutValue_ThrowsArgumentException(string option)
  {
    Assert.Throws<ArgumentException>(() => ClientArguments.Parse([option]));
  }

  [Theory]
  [InlineData("--api-url")]
  [InlineData("--authority")]
  [InlineData("--user-guide-url")]
  public void Parse_OptionBlankValue_ThrowsArgumentException(string option)
  {
    Assert.Throws<ArgumentException>(() => ClientArguments.Parse([option, " "]));
  }

  [Theory]
  [InlineData("--api-url", "localhost:5233/relative")]
  [InlineData("--api-url", "/relative")]
  [InlineData("--api-url", "ftp://localhost/")]
  [InlineData("--authority", "/realms/scrinium")]
  [InlineData("--authority", "ftp://localhost/realms/scrinium")]
  [InlineData("--user-guide-url", "docs/guide")]
  public void Parse_ValueNotAbsoluteHttp_ThrowsArgumentException(string option, string value)
  {
    ArgumentException ex = Assert.Throws<ArgumentException>(() => ClientArguments.Parse([option, value]));

    Assert.Equal("args", ex.ParamName);
  }

  [Fact]
  public void Parse_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => ClientArguments.Parse(null!)); // null! tests the guard.
  }
}