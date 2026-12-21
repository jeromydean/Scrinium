using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Ingestion;

/// <summary>
/// Returns the same synthetic metadata for any file (the title is the file name without its
/// extension). A stand-in for tests; the processing worker uses the Tika extractor (ING-5).
/// </summary>
public sealed class MockFileMetadataExtractor : IFileMetadataExtractor
{
  /// <summary>The synthetic author.</summary>
  public const string Author = "Synthetic Author";

  /// <summary>The fixed creation date, so date-filter tests are stable.</summary>
  public const string Created = "2026-01-01T00:00:00Z";

  /// <summary>The synthetic creating application.</summary>
  public const string CreatorApp = nameof(MockFileMetadataExtractor);

  /// <summary>The free key that marks the metadata as synthetic.</summary>
  public const string SyntheticKey = "synthetic";

  public Task<IReadOnlyList<MetadataEntry>> ExtractAsync(Stream fileStream, string fileName, string contentType, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileStream);
    ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

    IReadOnlyList<MetadataEntry> entries =
    [
      new(FileMetadataKeys.Title, Path.GetFileNameWithoutExtension(fileName)),
      new(FileMetadataKeys.Author, Author),
      new(FileMetadataKeys.Keyword, "synthetic"),
      new(FileMetadataKeys.Keyword, "scrinium"),
      new(FileMetadataKeys.Created, Created),
      new(FileMetadataKeys.CreatorApp, CreatorApp),
      new(SyntheticKey, "true"),
    ];
    return Task.FromResult(entries);
  }
}