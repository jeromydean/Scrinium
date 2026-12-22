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

  /// <summary>
  /// Returns the settings from <c>--api-url</c>, <c>--authority</c> and <c>--hide-planned</c>; each
  /// falls back to its default in <see cref="ScriniumClientOptions"/>. Other arguments are ignored.
  /// </summary>
  /// <param name="args">The command-line arguments.</param>
  /// <returns>The settings; the API address ends with <c>/</c>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="args"/> is null.</exception>
  /// <exception cref="ArgumentException">An option has no value, or the value is not an absolute http or https URL.</exception>
  public static ClientSettings Parse(string[] args)
  {
    ArgumentNullException.ThrowIfNull(args);

    string? apiUrl = FindValue(args, ApiUrlOption);
    string? authority = FindValue(args, AuthorityOption);

    return new ClientSettings(
      apiUrl is null ? ScriniumClientOptions.DefaultApiBaseUrl : ParseUrl(apiUrl, BaseAddress.Create, nameof(args)),
      authority is null ? ScriniumClientOptions.DefaultAuthority : ParseUrl(authority, CreateAbsoluteHttpUri, nameof(args)),
      args.Any(a => string.Equals(a, HidePlannedOption, StringComparison.OrdinalIgnoreCase)));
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

  private static Uri ParseUrl(string value, Func<string, Uri> create, string paramName)
  {
    try
    {
      return create(value);
    }
    catch (ArgumentException ex)
    {
      throw new ArgumentException(ex.Message, paramName, ex);
    }
  }

  // The issuer is kept as written (no trailing slash added): the server compares it as a string.
  private static Uri CreateAbsoluteHttpUri(string url)
  {
    if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
      || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
    {
      throw new ArgumentException($"'{url}' is not an absolute http or https URL.", nameof(url));
    }

    return uri;
  }
}