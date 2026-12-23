using System.Text.RegularExpressions;

namespace Scrinium.Core.Health;

/// <summary>
/// Groups error messages by cause (ADMIN-1): <see cref="KeyOf"/> keeps an error's first line and replaces quoted
/// values, ids and numbers with placeholders, so "Timeout after 30012 ms on sheet 4f2c…" and the same error on
/// another sheet share one key.
/// </summary>
public static partial class ErrorGroups
{
  /// <summary>The key of a blank error.</summary>
  public const string NoMessage = "(no error message)";

  /// <summary>The placeholder for a quoted value.</summary>
  public const string ValuePlaceholder = "<value>";

  /// <summary>The placeholder for an id (a GUID or a long hexadecimal value).</summary>
  public const string IdPlaceholder = "<id>";

  /// <summary>The placeholder for a number.</summary>
  public const string NumberPlaceholder = "<n>";

  /// <summary>The longest key.</summary>
  public const int MaxKeyLength = 300;

  /// <summary>The group key of <paramref name="error"/>; <see cref="NoMessage"/> when it is null or blank.</summary>
  public static string KeyOf(string? error)
  {
    if (string.IsNullOrWhiteSpace(error))
    {
      return NoMessage;
    }

    string line = error.Trim();
    int end = line.IndexOfAny(['\r', '\n']);
    if (end >= 0)
    {
      line = line[..end];
    }

    line = Quoted().Replace(line, ValuePlaceholder);
    line = Guid().Replace(line, IdPlaceholder);
    line = HexId().Replace(line, IdPlaceholder);
    line = Number().Replace(line, NumberPlaceholder);
    line = Spaces().Replace(line, " ").Trim();
    return line.Length > MaxKeyLength ? line[..MaxKeyLength] : line;
  }

  /// <summary>Groups dead deliveries by the key of their error, largest group first.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="deadLetters"/> is null.</exception>
  public static IReadOnlyList<DeadLetterGroup> GroupDeadLetters(IEnumerable<DeadLetter> deadLetters)
  {
    ArgumentNullException.ThrowIfNull(deadLetters);
    return deadLetters
      .GroupBy(d => KeyOf(d.Error), StringComparer.Ordinal)
      .Select(g =>
      {
        List<DeadLetter> letters = g.OrderBy(d => d.CreatedAt).ToList();
        return new DeadLetterGroup(
          g.Key,
          letters[^1].Error ?? NoMessage,
          letters.Count,
          letters[0].CreatedAt,
          letters[^1].CreatedAt,
          letters.Select(d => d.MessageType).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList());
      })
      .OrderByDescending(g => g.Count)
      .ThenBy(g => g.Key, StringComparer.Ordinal)
      .ToList();
  }

  /// <summary>Groups failed uploads by the stage they failed at and the key of their error, largest group first.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="failures"/> is null.</exception>
  public static IReadOnlyList<FailureGroup> GroupFailures(IEnumerable<FailedJob> failures)
  {
    ArgumentNullException.ThrowIfNull(failures);
    return failures
      .GroupBy(f => (f.Stage, Key: KeyOf(f.Error)))
      .Select(g => new FailureGroup(g.Key.Stage, g.Key.Key, g.Count(), g.Min(f => f.FailedAt), g.Max(f => f.FailedAt)))
      .OrderByDescending(g => g.Count)
      .ThenBy(g => g.Stage)
      .ThenBy(g => g.Key, StringComparer.Ordinal)
      .ToList();
  }

  // "..." '...' and `...`, without line breaks inside.
  [GeneratedRegex("""
    "[^"\r\n]*"|'[^'\r\n]*'|`[^`\r\n]*`
    """)]
  private static partial Regex Quoted();

  [GeneratedRegex("""
    \b[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}\b
    """)]
  private static partial Regex Guid();

  // Eight or more hexadecimal characters with at least one digit and one letter: a hash or a shortened id.
  [GeneratedRegex("""
    \b(?=[0-9a-fA-F]*[0-9])(?=[0-9a-fA-F]*[a-fA-F])[0-9a-fA-F]{8,}\b
    """)]
  private static partial Regex HexId();

  // Digits not glued to a letter before them, so "Http2Exception" stays but "30012ms" and "4.5" go.
  [GeneratedRegex("""
    (?<![A-Za-z0-9_<])[0-9]+(?:[.,][0-9]+)*
    """)]
  private static partial Regex Number();

  [GeneratedRegex("""
    \s+
    """)]
  private static partial Regex Spaces();
}