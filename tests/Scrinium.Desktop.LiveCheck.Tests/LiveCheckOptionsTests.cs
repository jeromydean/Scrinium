namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class LiveCheckOptionsTests
{
  private const string Output = "C:/out/screenshots";

  [Fact]
  public void Parse_NoArguments_UsesTheDefaults()
  {
    LiveCheckOptions options = LiveCheckOptions.Parse([], "token-123", Output);

    Assert.Equal(new Uri("http://localhost:5233/"), options.ApiUrl);
    Assert.Equal("token-123", options.Token);
    Assert.Equal(Output, options.OutputDirectory);
    Assert.Null(options.Only);
    Assert.Null(options.RefreshToken);
    Assert.False(options.RealWindow);
  }

  [Fact]
  public void Parse_RealWindowAmongOtherArguments_SetsItAndReadsTheRest()
  {
    LiveCheckOptions options = LiveCheckOptions.Parse(["--only", "docking-webview", "--real-window", "--output", "D:/shots"], "t", Output);

    Assert.True(options.RealWindow);
    Assert.Equal("docking-webview", options.Only);
    Assert.Equal("D:/shots", options.OutputDirectory);
  }

  [Fact]
  public void Parse_RealWindowTakenAsAValue_IsTheValueNotTheFlag()
  {
    LiveCheckOptions options = LiveCheckOptions.Parse(["--only", "--real-window"], "t", Output);

    Assert.Equal("--real-window", options.Only);
    Assert.False(options.RealWindow);
  }

  [Fact]
  public void Parse_RefreshToken_ReadsItTrimmed()
  {
    LiveCheckOptions options = LiveCheckOptions.Parse([], "token-123", Output, " refresh-123 ");

    Assert.Equal("refresh-123", options.RefreshToken);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void Parse_BlankRefreshToken_IsNull(string? refreshToken)
  {
    Assert.Null(LiveCheckOptions.Parse([], "token-123", Output, refreshToken).RefreshToken);
  }

  [Fact]
  public void Parse_WitnessToken_ReadsItTrimmed()
  {
    LiveCheckOptions options = LiveCheckOptions.Parse([], "token-123", Output, null, " witness-123 ");

    Assert.Equal("witness-123", options.WitnessToken);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void Parse_BlankWitnessToken_IsNull(string? witnessToken)
  {
    Assert.Null(LiveCheckOptions.Parse([], "token-123", Output, "refresh-123", witnessToken).WitnessToken);
  }

  [Fact]
  public void Parse_AllArguments_ReadsThem()
  {
    LiveCheckOptions options = LiveCheckOptions.Parse(
      ["--api-url", "https://api.example.test:8443/base", "--output", "D:/shots", "--only", "thumbnails"],
      " token-123 ",
      Output);

    Assert.Equal(new Uri("https://api.example.test:8443/base/"), options.ApiUrl);
    Assert.Equal("token-123", options.Token);
    Assert.Equal("D:/shots", options.OutputDirectory);
    Assert.Equal("thumbnails", options.Only);
  }

  [Fact]
  public void Parse_ApiUrlEndingWithSlash_KeepsIt()
  {
    LiveCheckOptions options = LiveCheckOptions.Parse(["--api-url", "http://localhost:5000/"], "t", Output);

    Assert.Equal(new Uri("http://localhost:5000/"), options.ApiUrl);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void Parse_NoToken_ThrowsNamingTheVariable(string? token)
  {
    ArgumentException ex = Assert.Throws<ArgumentException>(() => LiveCheckOptions.Parse([], token, Output));

    Assert.Contains(LiveCheckOptions.TokenVariable, ex.Message, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("--verbose")]
  [InlineData("thumbnails")]
  public void Parse_UnknownArgument_Throws(string argument)
  {
    ArgumentException ex = Assert.Throws<ArgumentException>(() => LiveCheckOptions.Parse([argument], "t", Output));

    Assert.Contains(argument, ex.Message, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("--only")]
  [InlineData("--api-url")]
  [InlineData("--output")]
  public void Parse_ArgumentWithoutValue_Throws(string argument)
  {
    ArgumentException ex = Assert.Throws<ArgumentException>(() => LiveCheckOptions.Parse([argument], "t", Output));

    Assert.Contains("needs a value", ex.Message, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("localhost:5233")]
  [InlineData("ftp://localhost/")]
  [InlineData("/relative")]
  public void Parse_ApiUrlNotHttp_Throws(string url)
  {
    Assert.Throws<ArgumentException>(() => LiveCheckOptions.Parse(["--api-url", url], "t", Output));
  }
}