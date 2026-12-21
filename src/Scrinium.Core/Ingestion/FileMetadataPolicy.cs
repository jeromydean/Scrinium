using Scrinium.Core.Models;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Decides which extracted metadata pairs are stored: keys follow <see cref="MetadataKey"/>,
/// location data is dropped, values are trimmed and cut, and at most <see cref="MaxPairs"/> pairs
/// are kept, in their original order. Ingestion runs it on every extractor's output.
/// </summary>
public static class FileMetadataPolicy
{
  /// <summary>The maximum length of a value (matches the database column); longer values are cut.</summary>
  public const int MaxValueLength = 1000;

  /// <summary>The maximum number of pairs kept per file; the rest are dropped.</summary>
  public const int MaxPairs = 200;

  private static readonly HashSet<string> LocationKeys = new(StringComparer.Ordinal)
  {
    "geo",
    "location",
    "latitude",
    "longitude",
    "altitude",
  };

  /// <summary>Applies the policy.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
  public static IReadOnlyList<MetadataEntry> Apply(IEnumerable<MetadataEntry> entries) => Apply(entries, out _);

  /// <summary>Applies the policy and reports how many otherwise valid pairs the pair limit dropped.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
  public static IReadOnlyList<MetadataEntry> Apply(IEnumerable<MetadataEntry> entries, out int droppedOverLimit)
  {
    ArgumentNullException.ThrowIfNull(entries);

    List<MetadataEntry> kept = [];
    droppedOverLimit = 0;
    foreach (MetadataEntry entry in entries)
    {
      MetadataEntry? accepted = Accept(entry);
      if (accepted is null)
      {
        continue;
      }

      if (kept.Count == MaxPairs)
      {
        droppedOverLimit++;
        continue;
      }

      kept.Add(accepted);
    }

    return kept;
  }

  /// <summary>
  /// Returns <c>true</c> for a normalized key that holds location data: any dot-separated part
  /// that starts with <c>gps</c> or is <c>geo</c>, <c>location</c>, <c>latitude</c>, <c>longitude</c> or
  /// <c>altitude</c> (so <c>gps.latitude</c>, <c>exif.gpslatitude</c> and Tika's <c>geo.lat</c> are all caught).
  /// </summary>
  public static bool IsLocationKey(string key)
  {
    ArgumentNullException.ThrowIfNull(key);

    foreach (string part in key.Split('.'))
    {
      if (part.StartsWith("gps", StringComparison.Ordinal) || LocationKeys.Contains(part))
      {
        return true;
      }
    }

    return false;
  }

  private static MetadataEntry? Accept(MetadataEntry? entry)
  {
    if (entry is null)
    {
      return null;
    }

    string? key = MetadataKey.Normalize(entry.Key);
    if (key is null || IsLocationKey(key))
    {
      return null;
    }

    string value = entry.Value?.Trim() ?? string.Empty;
    if (value.Length == 0)
    {
      return null;
    }

    if (value.Length > MaxValueLength)
    {
      value = value[..MaxValueLength];
    }

    return new MetadataEntry(key, value);
  }
}