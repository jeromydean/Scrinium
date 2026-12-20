using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads and writes source files (original uploads and their PDF conversions).</summary>
public interface ISourceFileRepository
{
  /// <summary>Returns a source file, or <c>null</c>.</summary>
  Task<SourceFile?> GetByIdAsync(Identity id, CancellationToken ct = default);

  /// <summary>
  /// Returns the source files with these ids, in no particular order. Unknown ids are skipped; an id given
  /// twice returns its file once. The files are not tracked for changes.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="ids"/> is null.</exception>
  Task<IReadOnlyList<SourceFile>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <summary>Returns an original upload with this content hash, or <c>null</c>.</summary>
  Task<SourceFile?> FindOriginalByContentHashAsync(string contentHash, CancellationToken ct = default);

  /// <summary>Adds a source file. Saves immediately.</summary>
  Task AddAsync(SourceFile sourceFile, CancellationToken ct = default);

  /// <summary>Adds the text of some pages. Saves immediately.</summary>
  Task AddPageTextsAsync(IEnumerable<PageText> pageTexts, CancellationToken ct = default);

  /// <summary>Adds metadata pairs of source files. Saves immediately.</summary>
  Task AddMetadataAsync(IEnumerable<SourceFileMetadata> metadata, CancellationToken ct = default);

  /// <summary>
  /// Returns a source file's metadata pairs ordered by <see cref="SourceFileMetadata.Ordinal"/>.
  /// For a conversion these are the original's pairs. Empty for an unknown file.
  /// </summary>
  Task<IReadOnlyList<SourceFileMetadata>> GetMetadataAsync(Identity sourceFileId, CancellationToken ct = default);

  /// <summary>
  /// Returns the metadata pairs stored on each of these files, grouped by file id and ordered by
  /// <see cref="SourceFileMetadata.Ordinal"/>. Unlike <see cref="GetMetadataAsync"/> it does not follow a
  /// conversion to its original: pass the originals' ids. A file without pairs, or an unknown id, has no entry.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="fileIds"/> is null.</exception>
  Task<IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>>> GetMetadataForFilesAsync(IReadOnlyCollection<Identity> fileIds, CancellationToken ct = default);
}