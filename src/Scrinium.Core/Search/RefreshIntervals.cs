using System.Text.RegularExpressions;

namespace Scrinium.Core.Search;

/// <summary>Checks a search index refresh interval an admin types (ADMIN-1).</summary>
public static partial class RefreshIntervals
{
  /// <summary>The value that turns refreshes off.</summary>
  public const string Never = "-1";

  /// <summary><c>true</c> for <c>-1</c> or a whole number from 1 with <c>ms</c>, <c>s</c> or <c>m</c>, e.g. <c>1s</c>, <c>500ms</c>, <c>2m</c>.</summary>
  public static bool IsValid(string? value) => value is not null && (value == Never || Pattern().IsMatch(value));

  [GeneratedRegex("^[1-9][0-9]{0,5}(ms|s|m)$", RegexOptions.CultureInvariant)]
  private static partial Regex Pattern();
}