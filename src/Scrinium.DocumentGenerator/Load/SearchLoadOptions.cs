using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Load;

/// <summary>The arguments of the <c>search-load</c> command (ADMIN-4): how many searches to send, for how long and as whom.</summary>
public sealed record SearchLoadOptions
{
  /// <summary>The shortest run: one progress line.</summary>
  public static readonly TimeSpan MinDuration = TimeSpan.FromSeconds(10);

  /// <summary>The highest <see cref="Rate"/>.</summary>
  public const int MaxRate = 6000;

  /// <summary>The highest <see cref="MaxInFlight"/>.</summary>
  public const int MaxMaxInFlight = 100;

  /// <summary>The usage text printed for bad arguments.</summary>
  public const string Usage =
    """
    Usage: Scrinium.DocumentGenerator search-load [options]
      --duration <time>       How long to run, e.g. 90s, 10m, 1h; at least 10s (default 10m). Ctrl+C ends it earlier.
      --rate <n>              User searches per minute, 1 to 6000 (default 60). Each one is several requests, as in the desktop.
      --pattern steady|wave   Always the rate, or rising and falling around it every 5 minutes (default wave).
      --max-in-flight <n>     Most searches running at once, 1 to 100 (default 8). Those due beyond it are skipped.
      --users user|admin|both Which dev users search (default both, taking turns).
      --seed <n>              The same seed gives the same searches (default 1).
      --api <url>             The API (default http://localhost:5233/).
      --token-url <url>       Keycloak's token endpoint, for refreshing tokens (default: the dev realm).
    Tokens come from SCRINIUM_SEED_USER_TOKEN and SCRINIUM_SEED_ADMIN_TOKEN (and optionally
    SCRINIUM_SEED_USER_REFRESH_TOKEN and SCRINIUM_SEED_ADMIN_REFRESH_TOKEN), never from arguments.
    """;

  /// <summary>How long to run.</summary>
  public TimeSpan Duration { get; init; } = TimeSpan.FromMinutes(10);

  /// <summary>User searches per minute.</summary>
  public int Rate { get; init; } = 60;

  /// <summary>How the rate changes over time.</summary>
  public SearchLoadPattern Pattern { get; init; } = SearchLoadPattern.Wave;

  /// <summary>The most user searches running at once.</summary>
  public int MaxInFlight { get; init; } = 8;

  /// <summary>Which dev users search.</summary>
  public SearchLoadUsers Users { get; init; } = SearchLoadUsers.Both;

  /// <summary>The seed of the searches.</summary>
  public int Seed { get; init; } = 1;

  /// <summary>The API to search.</summary>
  public Uri Api { get; init; } = SeedOptions.DefaultApi;

  /// <summary>Keycloak's token endpoint, for refreshing the dev tokens.</summary>
  public Uri TokenUrl { get; init; } = SeedOptions.DefaultTokenUrl;

  /// <summary>The dev users <see cref="Users"/> names.</summary>
  public IReadOnlyList<SampleUploader> DevUsers => Users switch
  {
    SearchLoadUsers.User => [SampleUploader.User],
    SearchLoadUsers.Admin => [SampleUploader.Admin],
    _ => [SampleUploader.User, SampleUploader.Admin],
  };

  /// <summary>Parses the arguments after <c>search-load</c>.</summary>
  /// <param name="args">The arguments.</param>
  /// <param name="options">The options, when the arguments are valid.</param>
  /// <param name="error">What is wrong, when they are not.</param>
  /// <returns>Whether the arguments are valid.</returns>
  public static bool TryParse(IReadOnlyList<string> args, [NotNullWhen(true)] out SearchLoadOptions? options, [NotNullWhen(false)] out string? error)
  {
    ArgumentNullException.ThrowIfNull(args);
    options = null;
    SearchLoadOptions parsed = new();
    HashSet<string> given = new(StringComparer.Ordinal);
    for (int i = 0; i < args.Count; i += 2)
    {
      string name = args[i];
      if (!given.Add(name))
      {
        error = name + " is given twice.";
        return false;
      }

      if (Apply(ref parsed, name, i + 1 < args.Count ? args[i + 1] : null) is { } problem)
      {
        error = problem;
        return false;
      }
    }

    options = parsed;
    error = null;
    return true;
  }

  private static string? Apply(ref SearchLoadOptions options, string name, string? value)
  {
    if (name is not ("--duration" or "--rate" or "--pattern" or "--max-in-flight" or "--users" or "--seed" or "--api" or "--token-url"))
    {
      return "Unknown option " + name + ".";
    }

    if (value is null)
    {
      return name + " needs a value.";
    }

    switch (name)
    {
      case "--duration" when SeedOptions.ParseDuration(value) is { } duration && duration >= MinDuration:
        options = options with { Duration = duration };
        return null;
      case "--duration":
        return "--duration must be at least 10s, such as 90s, 10m or 1h.";
      case "--rate" when WholeNumber(value, MaxRate) is { } rate:
        options = options with { Rate = rate };
        return null;
      case "--rate":
        return "--rate must be a whole number from 1 to 6000.";
      case "--pattern" when value is "steady" or "wave":
        options = options with { Pattern = value == "steady" ? SearchLoadPattern.Steady : SearchLoadPattern.Wave };
        return null;
      case "--pattern":
        return "--pattern must be steady or wave.";
      case "--max-in-flight" when WholeNumber(value, MaxMaxInFlight) is { } max:
        options = options with { MaxInFlight = max };
        return null;
      case "--max-in-flight":
        return "--max-in-flight must be a whole number from 1 to 100.";
      case "--users" when value is "user" or "admin" or "both":
        options = options with { Users = value switch { "user" => SearchLoadUsers.User, "admin" => SearchLoadUsers.Admin, _ => SearchLoadUsers.Both } };
        return null;
      case "--users":
        return "--users must be user, admin or both.";
      case "--seed" when int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int seed):
        options = options with { Seed = seed };
        return null;
      case "--seed":
        return "--seed must be a whole number.";
      case "--api" when SeedOptions.HttpUri(value) is { } api:
        options = options with { Api = api.AbsoluteUri.EndsWith('/') ? api : new Uri(api.AbsoluteUri + "/") };
        return null;
      case "--token-url" when SeedOptions.HttpUri(value) is { } tokenUrl:
        options = options with { TokenUrl = tokenUrl };
        return null;
      default:
        return name + " must be an http or https address.";
    }
  }

  private static int? WholeNumber(string value, int max) =>
    int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= 1 && number <= max ? number : null;
}