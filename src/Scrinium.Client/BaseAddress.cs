namespace Scrinium.Client;

/// <summary>Helpers for configuring <see cref="HttpClient.BaseAddress"/>.</summary>
public static class BaseAddress
{
  /// <summary>
  /// Creates an absolute http or https base address that always ends with <c>/</c>, so relative
  /// request paths (e.g. <c>api/search</c>) are appended instead of replacing the last path segment.
  /// </summary>
  /// <param name="url">The URL, e.g. <c>http://localhost:5233</c>.</param>
  /// <returns>The normalized base address.</returns>
  /// <exception cref="ArgumentException">The URL is empty, not absolute, or not http or https.</exception>
  public static Uri Create(string url)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(url);

    string normalized = url.EndsWith('/') ? url : url + "/";
    if (!Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri)
      || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
    {
      throw new ArgumentException($"'{url}' is not an absolute http or https URL.", nameof(url));
    }

    return uri;
  }
}