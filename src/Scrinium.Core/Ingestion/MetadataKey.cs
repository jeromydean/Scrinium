namespace Scrinium.Core.Ingestion;

/// <summary>
/// The rules for metadata keys: lowercase, spaces as <c>_</c>, only <c>a-z</c>, <c>0-9</c>,
/// <c>_</c>, <c>.</c> and <c>-</c>, 1 to <see cref="MaxLength"/> characters, starting with a
/// letter or digit. A key can never contain <c>=</c>, so <c>key=value</c> is unambiguous.
/// </summary>
public static class MetadataKey
{
  /// <summary>The maximum length of a key (matches the database column).</summary>
  public const int MaxLength = 64;

  /// <summary>
  /// Normalizes a raw key: lowercases it, turns whitespace into <c>_</c>, removes every other
  /// character that isn't allowed, removes leading characters that aren't a letter or digit, and
  /// cuts it to <see cref="MaxLength"/> characters.
  /// </summary>
  /// <returns>The normalized key, or <c>null</c> when nothing is left.</returns>
  public static string? Normalize(string? rawKey)
  {
    if (rawKey is null)
    {
      return null;
    }

    char[] buffer = new char[Math.Min(rawKey.Length, MaxLength)];
    int length = 0;
    foreach (char raw in rawKey)
    {
      if (length == buffer.Length)
      {
        break;
      }

      char c = char.IsWhiteSpace(raw) ? '_' : char.ToLowerInvariant(raw);
      if (!IsAllowed(c))
      {
        continue;
      }

      if (length == 0 && !IsLetterOrDigit(c))
      {
        continue;
      }

      buffer[length++] = c;
    }

    return length == 0 ? null : new string(buffer, 0, length);
  }

  /// <summary>Returns <c>true</c> when <paramref name="key"/> already follows every key rule.</summary>
  public static bool IsValid(string? key)
  {
    if (string.IsNullOrEmpty(key) || key.Length > MaxLength || !IsLetterOrDigit(key[0]))
    {
      return false;
    }

    return key.All(IsAllowed);
  }

  private static bool IsLetterOrDigit(char c) => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c);

  private static bool IsAllowed(char c) => IsLetterOrDigit(c) || c is '_' or '.' or '-';
}