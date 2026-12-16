namespace Scrinium.Infrastructure.Http;

/// <summary>Helpers for configuring <see cref="HttpClient.BaseAddress"/>.</summary>
public static class BaseAddress
{
  /// <summary>
  /// Creates an absolute base address that always ends with <c>/</c>, so relative request
  /// paths (e.g. <c>select</c>) are appended instead of replacing the last path segment.
  /// </summary>
  /// <param name="url">The configured URL, e.g. <c>http://localhost:8983/solr/scrinium</c>.</param>
  /// <returns>The normalized base address.</returns>
  /// <exception cref="ArgumentException">The URL is empty or not absolute.</exception>
  public static Uri Create(string url)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(url);

    string normalized = url.EndsWith('/') ? url : url + "/";
    if (!Uri.TryCreate(normalized, UriKind.Absolute, out Uri? uri))
    {
      throw new ArgumentException($"'{url}' is not an absolute URL.", nameof(url));
    }

    return uri;
  }
}