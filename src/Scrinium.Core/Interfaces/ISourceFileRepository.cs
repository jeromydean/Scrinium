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

  /// <summary>Returns the PDF conversion of an original, or <c>null</c> when it has none (yet).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="originalId"/> is null.</exception>
  Task<SourceFile?> FindConversionAsync(Identity originalId, CancellationToken ct = default);

  /// <summary>Adds a source file. Saves immediately.</summary>
  Task AddAsync(SourceFile sourceFile, CancellationToken ct = default);

  /// <summary>Saves changes to a source file read through this repository (its status and page count).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFile"/> is null.</exception>
  Task UpdateAsync(SourceFile sourceFile, CancellationToken ct = default);

  /// <summary>
  /// Replaces every page text of a source file with <paramref name="pageTexts"/>, so a retried split
  /// leaves one set. Saves immediately.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">A page text belongs to another file.</exception>
  Task ReplacePageTextsAsync(Identity sourceFileId, IReadOnlyCollection<PageText> pageTexts, CancellationToken ct = default);

  /// <summary>
  /// Returns the page texts stored for a source file, ordered by <see cref="PageText.SourceIndex"/>. Empty for
  /// a file without page texts or an unknown file. The texts are not tracked for changes.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> is null.</exception>
  Task<IReadOnlyList<PageText>> GetPageTextsAsync(Identity sourceFileId, CancellationToken ct = default);

  /// <summary>
  /// Inserts the given page texts of a source file, replacing a stored text of the same page; the file's other
  /// pages keep theirs (unlike <see cref="ReplacePageTextsAsync"/>). Saves immediately.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">A page text belongs to another file, or a page is given twice.</exception>
  Task UpsertPageTextsAsync(Identity sourceFileId, IReadOnlyCollection<PageText> pageTexts, CancellationToken ct = default);

  /// <summary>
  /// Replaces every metadata pair of a source file with <paramref name="metadata"/>, so a retried
  /// extraction leaves one set. Saves immediately.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">A pair belongs to another file.</exception>
  Task ReplaceMetadataAsync(Identity sourceFileId, IReadOnlyCollection<SourceFileMetadata> metadata, CancellationToken ct = default);

  /// <summary>
  /// Replaces every barcode of a source file with <paramref name="barcodes"/> (ING-8), so a retried stage leaves one set.
  /// Saves immediately.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">A barcode belongs to another file.</exception>
  Task ReplacePageBarcodesAsync(Identity sourceFileId, IReadOnlyCollection<PageBarcode> barcodes, CancellationToken ct = default);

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

  /// <summary>
  /// Sets a <see cref="SourceFileStatus.Failed"/> file back to <see cref="SourceFileStatus.Pending"/> (a retried
  /// upload, API-2) in one guarded update, so of two retries at once only one reopens it.
  /// </summary>
  /// <returns><c>true</c> when this call reopened it; <c>false</c> when it wasn't failed.</returns>
  Task<bool> ReopenIfFailedAsync(Identity sourceFileId, CancellationToken ct = default);
}