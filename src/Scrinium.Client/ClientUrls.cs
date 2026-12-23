namespace Scrinium.Client;

/// <summary>Checks the URLs of the client's settings, from the command line or <c>appsettings.json</c>.</summary>
internal static class ClientUrls
{
  /// <summary>The API address: absolute http or https, with a trailing <c>/</c> added.</summary>
  /// <exception cref="ArgumentException">The value is not an absolute http or https URL.</exception>
  public static Uri ApiBase(string value, string paramName) => Parse(value, BaseAddress.Create, paramName);

  /// <summary>An absolute http or https URL kept as written (the issuer is compared as a string).</summary>
  /// <exception cref="ArgumentException">The value is not an absolute http or https URL.</exception>
  public static Uri AbsoluteHttp(string value, string paramName) => Parse(value, CreateAbsoluteHttpUri, paramName);

  private static Uri Parse(string value, Func<string, Uri> create, string paramName)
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