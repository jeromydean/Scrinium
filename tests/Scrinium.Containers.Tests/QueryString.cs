namespace Scrinium.Containers.Tests;

/// <summary>Builds a relative URL with an escaped query string (no hand-built query text).</summary>
public static class QueryString
{
  /// <summary>Returns <paramref name="path"/> followed by <c>?</c> and the escaped parameters.</summary>
  public static string Build(string path, params IReadOnlyList<KeyValuePair<string, string>> parameters)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(path);
    ArgumentNullException.ThrowIfNull(parameters);

    IEnumerable<string> pairs = parameters.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value));
    return path + "?" + string.Join("&", pairs);
  }
}