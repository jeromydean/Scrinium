using System.Globalization;

namespace Scrinium.Core.Search;

/// <summary>
/// Names of the concrete search indexes behind the alias (ADMIN-1): <c>&lt;alias&gt;-&lt;yyyyMMddHHmmss&gt;</c>, the
/// UTC time it was made. Search and the indexer always use the alias.
/// </summary>
public static class SearchIndexNames
{
  /// <summary>The format of the time part.</summary>
  public const string TimeFormat = "yyyyMMddHHmmss";

  /// <summary>The concrete index name for <paramref name="alias"/> made at <paramref name="at"/>.</summary>
  /// <exception cref="ArgumentException"><paramref name="alias"/> is blank.</exception>
  public static string Concrete(string alias, DateTimeOffset at)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(alias);
    return alias + "-" + at.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
  }

  /// <summary><c>true</c> when <paramref name="index"/> is a concrete index of <paramref name="alias"/>.</summary>
  public static bool IsConcreteOf(string alias, string? index) =>
    index is not null
      && index.Length == alias.Length + 1 + TimeFormat.Length
      && index.StartsWith(alias + "-", StringComparison.Ordinal)
      && DateTime.TryParseExact(index[(alias.Length + 1)..], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}