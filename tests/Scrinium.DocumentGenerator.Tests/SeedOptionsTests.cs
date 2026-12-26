using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SeedOptionsTests
{
  [Fact]
  public void TryParse_NoArguments_GivesTheDefaults()
  {
    Assert.True(SeedOptions.TryParse([], out SeedOptions? options, out _));

    Assert.Equal(1000, options.Count);
    Assert.Equal(1, options.Seed);
    Assert.Equal(0, options.ScanShare);
    Assert.False(options.Fast);
    Assert.Equal(200, options.MaxInFlight);
    Assert.Equal(4, options.Uploads);
    Assert.Equal(TimeSpan.FromMinutes(10), options.StallTimeout);
    Assert.Equal(190, options.SpreadDays);
    Assert.False(options.Force);
    Assert.False(options.IsExport);
    Assert.Equal(new Uri("http://localhost:5233/"), options.Api);
  }

  [Fact]
  public void TryParse_EveryUploadOption_IsRead()
  {
    string[] args =
    [
      "--count", "1200", "--seed", "-7", "--scan-share", "0.25", "--max-in-flight", "50", "--uploads", "64", "--stall-timeout", "90s",
      "--force", "--api", "http://example.test:5000", "--token-url", "http://keycloak.test/token",
    ];

    Assert.True(SeedOptions.TryParse(args, out SeedOptions? options, out string? error), error);

    Assert.Equal(1200, options.Count);
    Assert.Equal(-7, options.Seed);
    Assert.Equal(0.25, options.ScanShare);
    Assert.Equal(50, options.MaxInFlight);
    Assert.Equal(64, options.Uploads);
    Assert.Equal(TimeSpan.FromSeconds(90), options.StallTimeout);
    Assert.True(options.Force);
    Assert.Equal(new Uri("http://example.test:5000/"), options.Api);
    Assert.Equal(new Uri("http://keycloak.test/token"), options.TokenUrl);
  }

  [Fact]
  public void TryParse_Fast_IsRead()
  {
    Assert.True(SeedOptions.TryParse(["--fast", "--count", "1000000"], out SeedOptions? options, out string? error), error);

    Assert.True(options.Fast);
    Assert.Equal(1_000_000, options.Count);
  }

  [Fact]
  public void TryParse_FastWithOutput_IsAllowed()
  {
    Assert.True(SeedOptions.TryParse(["--fast", "--output", "out"], out SeedOptions? options, out string? error), error);

    Assert.True(options.Fast);
    Assert.True(options.IsExport);
  }

  [Fact]
  public void TryParse_FastWithScanShare_Fails()
  {
    Assert.False(SeedOptions.TryParse(["--fast", "--scan-share", "0.1"], out SeedOptions? options, out string? error));

    Assert.Null(options);
    Assert.Contains("--fast", error, StringComparison.Ordinal);
    Assert.Contains("--scan-share", error, StringComparison.Ordinal);
  }

  [Fact]
  public void TryParse_Output_SwitchesToExport()
  {
    Assert.True(SeedOptions.TryParse(["--output", "C:\\export", "--count", "5"], out SeedOptions? options, out _));

    Assert.True(options.IsExport);
    Assert.Equal("C:\\export", options.OutputFolder);
    Assert.Equal(5, options.Count);
  }

  [Theory]
  [InlineData("0", 0)]
  [InlineData("730", 730)]
  public void TryParse_SpreadDays_IsRead(string value, int expected)
  {
    Assert.True(SeedOptions.TryParse(["--spread-days", value], out SeedOptions? options, out string? error), error);

    Assert.Equal(expected, options.SpreadDays);
  }

  [Theory]
  [InlineData("--count", "0")]
  [InlineData("--count", "-5")]
  [InlineData("--count", "many")]
  [InlineData("--scan-share", "1.5")]
  [InlineData("--max-in-flight", "0")]
  [InlineData("--uploads", "0")]
  [InlineData("--uploads", "65")]
  [InlineData("--spread-days", "-1")]
  [InlineData("--spread-days", "731")]
  [InlineData("--spread-days", "some")]
  [InlineData("--stall-timeout", "soon")]
  [InlineData("--stall-timeout", "0s")]
  [InlineData("--api", "ftp://example.test")]
  [InlineData("--bogus", "1")]
  public void TryParse_BadValue_Fails(string name, string value)
  {
    Assert.False(SeedOptions.TryParse([name, value], out SeedOptions? options, out string? error));

    Assert.Null(options);
    Assert.Contains(name, error, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("--count")]
  [InlineData("--unknown")]
  public void TryParse_OptionWithoutValue_Fails(string name)
  {
    Assert.False(SeedOptions.TryParse([name], out _, out string? error));

    Assert.Contains(name, error, StringComparison.Ordinal);
  }

  [Fact]
  public void TryParse_OptionTwice_Fails()
  {
    Assert.False(SeedOptions.TryParse(["--count", "1", "--count", "2"], out _, out string? error));

    Assert.Contains("twice", error, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("--api", "http://localhost:5233")]
  [InlineData("--max-in-flight", "10")]
  [InlineData("--uploads", "8")]
  [InlineData("--spread-days", "0")]
  [InlineData("--stall-timeout", "5m")]
  [InlineData("--token-url", "http://localhost:8180/token")]
  public void TryParse_UploadOptionWithOutput_Fails(string name, string value)
  {
    Assert.False(SeedOptions.TryParse(["--output", "out", name, value], out _, out string? error));

    Assert.Contains(name, error, StringComparison.Ordinal);
    Assert.Contains("--output", error, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("250ms", 250)]
  [InlineData("90s", 90_000)]
  [InlineData("10m", 600_000)]
  [InlineData("1h", 3_600_000)]
  [InlineData("00:00:05", 5_000)]
  public void ParseDuration_Text_GivesTheDuration(string text, long milliseconds)
  {
    Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), SeedOptions.ParseDuration(text));
  }

  [Theory]
  [InlineData("")]
  [InlineData("-5m")]
  [InlineData("5 minutes")]
  [InlineData("00:00:00")]
  public void ParseDuration_NotAPositiveDuration_GivesNull(string text)
  {
    Assert.Null(SeedOptions.ParseDuration(text));
  }
}