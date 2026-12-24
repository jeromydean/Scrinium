using Scrinium.DocumentGenerator.Load;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SearchLoadOptionsTests
{
  [Fact]
  public void TryParse_NoArguments_GivesTheDefaults()
  {
    Assert.True(SearchLoadOptions.TryParse([], out SearchLoadOptions? options, out _));

    Assert.Equal((TimeSpan.FromMinutes(10), 60, SearchLoadPattern.Wave, 8, SearchLoadUsers.Both, 1), (options.Duration, options.Rate, options.Pattern, options.MaxInFlight, options.Users, options.Seed));
    Assert.Equal((SeedOptions.DefaultApi, SeedOptions.DefaultTokenUrl), (options.Api, options.TokenUrl));
    Assert.Equal([SampleUploader.User, SampleUploader.Admin], options.DevUsers);
  }

  [Fact]
  public void TryParse_EveryOption_IsRead()
  {
    string[] args =
    [
      "--duration", "90s", "--rate", "300", "--pattern", "steady", "--max-in-flight", "20", "--users", "admin", "--seed", "-7",
      "--api", "http://example.test:5000", "--token-url", "http://keycloak.test/token",
    ];

    Assert.True(SearchLoadOptions.TryParse(args, out SearchLoadOptions? options, out string? error), error);

    Assert.Equal((TimeSpan.FromSeconds(90), 300, SearchLoadPattern.Steady, 20, SearchLoadUsers.Admin, -7), (options.Duration, options.Rate, options.Pattern, options.MaxInFlight, options.Users, options.Seed));
    Assert.Equal((new Uri("http://example.test:5000/"), new Uri("http://keycloak.test/token")), (options.Api, options.TokenUrl));
    Assert.Equal([SampleUploader.Admin], options.DevUsers);
  }

  [Fact]
  public void TryParse_UsersUser_IsOnlyTheUser()
  {
    Assert.True(SearchLoadOptions.TryParse(["--users", "user", "--pattern", "wave"], out SearchLoadOptions? options, out string? error), error);

    Assert.Equal([SampleUploader.User], options.DevUsers);
  }

  [Theory]
  [InlineData("--duration must be at least 10s, such as 90s, 10m or 1h.", "--duration", "9s")]
  [InlineData("--duration must be at least 10s, such as 90s, 10m or 1h.", "--duration", "soon")]
  [InlineData("--rate must be a whole number from 1 to 6000.", "--rate", "0")]
  [InlineData("--rate must be a whole number from 1 to 6000.", "--rate", "6001")]
  [InlineData("--pattern must be steady or wave.", "--pattern", "random")]
  [InlineData("--max-in-flight must be a whole number from 1 to 100.", "--max-in-flight", "0")]
  [InlineData("--max-in-flight must be a whole number from 1 to 100.", "--max-in-flight", "101")]
  [InlineData("--users must be user, admin or both.", "--users", "nobody")]
  [InlineData("--seed must be a whole number.", "--seed", "x")]
  [InlineData("--api must be an http or https address.", "--api", "ftp://x")]
  [InlineData("--token-url must be an http or https address.", "--token-url", "x")]
  [InlineData("--rate needs a value.", "--rate")]
  [InlineData("--rate is given twice.", "--rate", "5", "--rate", "6")]
  [InlineData("Unknown option --help.", "--help")]
  [InlineData("Unknown option --count.", "--count", "5")]
  public void TryParse_BadArguments_SaysWhatIsWrong(string expected, params string[] args)
  {
    Assert.False(SearchLoadOptions.TryParse(args, out SearchLoadOptions? options, out string? error));

    Assert.Null(options);
    Assert.Equal(expected, error);
  }
}