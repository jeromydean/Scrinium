using System.Diagnostics.CodeAnalysis;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Encodes a metadata pair as one string, <c>key=value</c>, for exact-match search fields such as
/// <c>file_meta</c>. A key never contains <c>=</c> (<see cref="MetadataKey"/>), so a pair splits at its
/// first <c>=</c> and the value may contain more of them.
/// </summary>
public static class MetadataPairs
{
  /// <summary>The character between a key and its value.</summary>
  public const char Separator = '=';

  /// <summary>Encodes a pair as <c>key=value</c>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="key"/> or <paramref name="value"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="key"/> breaks the <see cref="MetadataKey"/> rules.</exception>
  public static string Encode(string key, string value)
  {
    ArgumentNullException.ThrowIfNull(key);
    ArgumentNullException.ThrowIfNull(value);

    if (!MetadataKey.IsValid(key))
    {
      throw new ArgumentException($"The metadata key '{key}' is not normalized.", nameof(key));
    }

    return string.Concat(key, Separator.ToString(), value);
  }

  /// <summary>
  /// Splits <c>key=value</c> at its first <c>=</c>. Fails when there is no <c>=</c> or the key breaks
  /// the <see cref="MetadataKey"/> rules; the value may be empty.
  /// </summary>
  /// <returns><c>true</c> when <paramref name="pair"/> is a valid pair.</returns>
  public static bool TryParse(string? pair, [NotNullWhen(true)] out string? key, [NotNullWhen(true)] out string? value)
  {
    key = null;
    value = null;
    if (pair is null)
    {
      return false;
    }

    int separator = pair.IndexOf(Separator, StringComparison.Ordinal);
    if (separator < 0 || !MetadataKey.IsValid(pair[..separator]))
    {
      return false;
    }

    key = pair[..separator];
    value = pair[(separator + 1)..];
    return true;
  }
}