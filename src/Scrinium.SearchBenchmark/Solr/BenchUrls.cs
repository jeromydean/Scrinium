namespace Scrinium.SearchBenchmark.Solr;

/// <summary>Builds relative URLs with an escaped query string (no hand-built query text).</summary>
public static class BenchUrls
{
  /// <summary>Returns <paramref name="path"/> followed by <c>?</c> and the escaped parameters.</summary>
  /// <exception cref="ArgumentException"><paramref name="path"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="parameters"/> is null.</exception>
  public static string Build(string path, params IReadOnlyList<KeyValuePair<string, string>> parameters)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(path);
    ArgumentNullException.ThrowIfNull(parameters);

    IEnumerable<string> pairs = parameters.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value));
    return parameters.Count == 0 ? path : path + "?" + string.Join("&", pairs);
  }

  /// <summary>One query parameter.</summary>
  public static KeyValuePair<string, string> Param(string name, string value) => new(name, value);

  /// <summary>Returns the core's path segment followed by <c>/</c> and <paramref name="relative"/>.</summary>
  /// <exception cref="ArgumentException">An argument is blank.</exception>
  public static string InCore(string core, string relative)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(core);
    ArgumentException.ThrowIfNullOrWhiteSpace(relative);
    return Uri.EscapeDataString(core) + "/" + relative;
  }
}