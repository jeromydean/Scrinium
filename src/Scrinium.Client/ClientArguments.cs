namespace Scrinium.Client;

/// <summary>Reads the client's command-line arguments.</summary>
public static class ClientArguments
{
  /// <summary>The option that sets the API address, e.g. <c>--api-url http://localhost:5233</c>.</summary>
  public const string ApiUrlOption = "--api-url";

  /// <summary>The option that sets the sign-in issuer, e.g. <c>--authority http://localhost:8180/realms/scrinium</c>.</summary>
  public const string AuthorityOption = "--authority";

  /// <summary>The flag that hides the planned parts shown disabled (UI-28): <c>--hide-planned</c>, no value.</summary>
  public const string HidePlannedOption = "--hide-planned";

  /// <summary>The option that sets where the Help menu's User guide leads (HELP-1), e.g. <c>--user-guide-url https://docs.example/</c>.</summary>
  public const string UserGuideUrlOption = "--user-guide-url";

  /// <summary>
  /// Returns the settings from <c>--api-url</c>, <c>--authority</c>, <c>--hide-planned</c> and <c>--user-guide-url</c>;
  /// each falls back to its default in <see cref="ScriniumClientOptions"/>. Other arguments are ignored.
  /// </summary>
  /// <param name="args">The command-line arguments.</param>
  /// <returns>The settings; the API address ends with <c>/</c>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
  /// <exception cref="ArgumentException">An option has no value, or the value is not an absolute http or https URL.</exception>
  public static ClientSettings Parse(string[] args) => Parse(args, ClientSettings.Default);

  /// <summary>
  /// Returns <paramref name="defaults"/> (e.g. from <c>appsettings.json</c>, <see cref="ClientConfiguration"/>) with
  /// what the command line sets instead: <c>--api-url</c>, <c>--authority</c>, <c>--user-guide-url</c>, and
  /// <c>--hide-planned</c>, which can only turn hiding on. Other arguments are ignored.
  /// </summary>
  /// <param name="args">The command-line arguments.</param>
  /// <param name="defaults">The settings the arguments override.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">An option has no value, or the value is not an absolute http or https URL.</exception>
  public static ClientSettings Parse(string[] args, ClientSettings defaults)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentNullException.ThrowIfNull(defaults);

    string? apiUrl = FindValue(args, ApiUrlOption);
    string? authority = FindValue(args, AuthorityOption);
    string? userGuideUrl = FindValue(args, UserGuideUrlOption);

    return new ClientSettings(
      apiUrl is null ? defaults.ApiBaseUrl : ClientUrls.ApiBase(apiUrl, nameof(args)),
      authority is null ? defaults.Authority : ClientUrls.AbsoluteHttp(authority, nameof(args)),
      defaults.HidePlanned || args.Any(a => string.Equals(a, HidePlannedOption, StringComparison.OrdinalIgnoreCase)),
      userGuideUrl is null ? defaults.UserGuideUrl : ClientUrls.AbsoluteHttp(userGuideUrl, nameof(args)));
  }

  private static string? FindValue(string[] args, string option)
  {
    int index = Array.FindIndex(args, a => string.Equals(a, option, StringComparison.OrdinalIgnoreCase));
    if (index < 0)
    {
      return null;
    }

    if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
    {
      throw new ArgumentException($"{option} needs a URL.", nameof(args));
    }

    return args[index + 1];
  }
}