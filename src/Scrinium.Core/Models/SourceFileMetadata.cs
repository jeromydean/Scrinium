using Scrinium.Core.Ingestion;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One key/value pair of a source file's embedded metadata (title, author, dates, …). Belongs to
/// the source file, never changes after extraction, and is keyed by
/// (<see cref="SourceFileId"/>, <see cref="Ordinal"/>) so a key may repeat. For a PDF conversion
/// the rows are stored on the original.
/// </summary>
public sealed class SourceFileMetadata
{
  private SourceFileMetadata() { }

  /// <summary>The source file the pair belongs to.</summary>
  public Identity SourceFileId { get; private set; } = default!;

  /// <summary>The 0-based position of the pair in the file's metadata.</summary>
  public int Ordinal { get; private set; }

  /// <summary>The normalized key (see <see cref="MetadataKey"/>).</summary>
  public string Key { get; private set; } = default!;

  /// <summary>The value, at most <see cref="FileMetadataPolicy.MaxValueLength"/> characters.</summary>
  public string Value { get; private set; } = default!;

  /// <summary>Creates one metadata pair.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/>, <paramref name="key"/> or <paramref name="value"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="ordinal"/> is negative.</exception>
  /// <exception cref="ArgumentException"><paramref name="key"/> isn't normalized, or <paramref name="value"/> is too long.</exception>
  public static SourceFileMetadata Create(Identity sourceFileId, int ordinal, string key, string value)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
    ArgumentNullException.ThrowIfNull(key);
    ArgumentNullException.ThrowIfNull(value);

    if (!MetadataKey.IsValid(key))
    {
      throw new ArgumentException($"The metadata key '{key}' is not normalized.", nameof(key));
    }

    if (value.Length > FileMetadataPolicy.MaxValueLength)
    {
      throw new ArgumentException($"A metadata value cannot be longer than {FileMetadataPolicy.MaxValueLength} characters.", nameof(value));
    }

    return new SourceFileMetadata
    {
      SourceFileId = sourceFileId,
      Ordinal = ordinal,
      Key = key,
      Value = value,
    };
  }
}