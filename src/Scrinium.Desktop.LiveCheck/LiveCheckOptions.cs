namespace Scrinium.Desktop.LiveCheck;

/// <summary>What the live check runs against, read from the command line and the environment.</summary>
/// <param name="ApiUrl">The API's address, ending with <c>/</c>.</param>
/// <param name="Token">The access token the client signs in with.</param>
/// <param name="OutputDirectory">Where screenshots are written.</param>
/// <param name="Only">The one check to run, or <c>null</c> for all.</param>
/// <param name="RefreshToken">The refresh token issued with <paramref name="Token"/>, or <c>null</c> when none was given.</param>
/// <param name="RealWindow">
/// <c>true</c> to run the real-window checks (DOCK-1) on the desktop platform, with real web views,
/// instead of the headless checks.
/// </param>
/// <param name="WitnessToken">
/// An access token of a second dev user (SEC-1: the <c>access</c> check confirms what that person can see),
/// or <c>null</c> when none was given.
/// </param>
public sealed record LiveCheckOptions(Uri ApiUrl, string Token, string OutputDirectory, string? Only, string? RefreshToken = null, bool RealWindow = false, string? WitnessToken = null)
{
  /// <summary>The environment variable holding the access token.</summary>
  public const string TokenVariable = "SCRINIUM_LIVE_TOKEN";

  /// <summary>The environment variable holding the refresh token (optional; the renewal check needs it).</summary>
  public const string RefreshTokenVariable = "SCRINIUM_LIVE_REFRESH_TOKEN";

  /// <summary>The environment variable holding a second dev user's access token (optional; the access check needs it).</summary>
  public const string WitnessTokenVariable = "SCRINIUM_LIVE_WITNESS_TOKEN";

  /// <summary>The API's address when <c>--api-url</c> is not given (the API's <c>http</c> launch profile).</summary>
  public static readonly Uri DefaultApiUrl = new("http://localhost:5233/");

  /// <summary>The usage text printed for bad arguments.</summary>
  public const string Usage =
    "Usage: Scrinium.Desktop.LiveCheck [--api-url <url>] [--output <directory>] [--only <check>] [--real-window]\n"
    + "--real-window runs the checks that need a real window and real web views (docking-webview) instead of the headless ones.\n"
    + "The access token is read from the " + TokenVariable + " environment variable and its refresh token from "
    + RefreshTokenVariable + ", and a second dev user's token from " + WitnessTokenVariable + " (docker/ui-live-check.ps1 sets all three).";

  /// <summary>Reads the options.</summary>
  /// <param name="args">The command-line arguments.</param>
  /// <param name="token">The value of <see cref="TokenVariable"/>, or <c>null</c> when unset.</param>
  /// <param name="defaultOutputDirectory">Where screenshots go when <c>--output</c> is not given.</param>
  /// <param name="refreshToken">The value of <see cref="RefreshTokenVariable"/>, or <c>null</c> when unset; blank counts as unset.</param>
  /// <param name="witnessToken">The value of <see cref="WitnessTokenVariable"/>, or <c>null</c> when unset; blank counts as unset.</param>
  /// <exception cref="ArgumentException">An unknown or incomplete argument, a bad URL, or no token; the message says which.</exception>
  public static LiveCheckOptions Parse(IReadOnlyList<string> args, string? token, string defaultOutputDirectory, string? refreshToken = null, string? witnessToken = null)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentException.ThrowIfNullOrWhiteSpace(defaultOutputDirectory);

    Uri apiUrl = DefaultApiUrl;
    string outputDirectory = defaultOutputDirectory;
    string? only = null;
    bool realWindow = false;
    for (int i = 0; i < args.Count; i++)
    {
      string name = args[i];
      if (name == "--real-window")
      {
        realWindow = true;
        continue;
      }

      if (name is not ("--api-url" or "--output" or "--only"))
      {
        throw new ArgumentException($"Unknown argument '{name}'.");
      }

      if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]))
      {
        throw new ArgumentException($"{name} needs a value.");
      }

      string value = args[++i];
      switch (name)
      {
        case "--api-url":
          apiUrl = ParseApiUrl(value);
          break;
        case "--output":
          outputDirectory = value;
          break;
        default:
          only = value;
          break;
      }
    }

    if (string.IsNullOrWhiteSpace(token))
    {
      throw new ArgumentException($"No access token: set {TokenVariable}.");
    }

    return new LiveCheckOptions(apiUrl, token.Trim(), outputDirectory, only, string.IsNullOrWhiteSpace(refreshToken) ? null : refreshToken.Trim(), realWindow,
      string.IsNullOrWhiteSpace(witnessToken) ? null : witnessToken.Trim());
  }

  private static Uri ParseApiUrl(string value)
  {
    if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
    {
      throw new ArgumentException($"--api-url '{value}' is not an http(s) address.");
    }

    return url.AbsoluteUri.EndsWith('/') ? url : new Uri(url.AbsoluteUri + "/");
  }
}