using Scrinium.Core.Ingestion;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// A stored file that sheets point at: either an original upload, or a PDF conversion of an
/// original that has no fixed pages (e.g. DOCX). Sheets always point at a file that has pages.
/// </summary>
public sealed class SourceFile
{
  /// <summary>The maximum length of <see cref="FileName"/> (matches the database column).</summary>
  public const int MaxFileNameLength = 255;

  /// <summary>The length of <see cref="ContentHash"/>: a lowercase hex SHA-256.</summary>
  public const int ContentHashLength = 64;

  private SourceFile() { }

  /// <summary>The source file id.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>The blob key of the stored file.</summary>
  public string BlobKey { get; private set; } = default!;

  /// <summary>The original file name (for a conversion, the original's name).</summary>
  public string FileName { get; private set; } = default!;

  /// <summary>The MIME type of the stored file.</summary>
  public string ContentType { get; private set; } = default!;

  /// <summary>The size of the stored file in bytes.</summary>
  public long SizeBytes { get; private set; }

  /// <summary>The lowercase hex SHA-256 of the stored file, used to store identical uploads once.</summary>
  public string ContentHash { get; private set; } = default!;

  /// <summary>The number of pages or frames, or <c>null</c> when the format has no fixed pages.</summary>
  public int? PageCount { get; private set; }

  /// <summary>
  /// Where processing of the file stands. Sheets are only made from a <see cref="SourceFileStatus.Ready"/>
  /// file; while it is <see cref="SourceFileStatus.Pending"/>, <see cref="PageCount"/> may not be known yet.
  /// </summary>
  public SourceFileStatus Status { get; private set; }

  /// <summary>The original this file was converted from, or <c>null</c> when this is an original upload.</summary>
  public Identity? ConvertedFromId { get; private set; }

  /// <summary><c>true</c> when this file is a PDF conversion of another source file.</summary>
  public bool IsConversion => ConvertedFromId is not null;

  /// <summary>
  /// Creates the record of a just-uploaded original that still has to be processed: it is
  /// <see cref="SourceFileStatus.Pending"/> and its page count is not known yet.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
  /// <exception cref="ArgumentException">A text argument is blank or <paramref name="contentHash"/> is not a SHA-256 hex string.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sizeBytes"/> is negative.</exception>
  public static SourceFile CreateOriginal(Identity id, string blobKey, string fileName, string contentType, long sizeBytes, string contentHash)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

    return Create(id, blobKey, fileName, contentType, sizeBytes, contentHash, pageCount: null, convertedFromId: null, SourceFileStatus.Pending);
  }

  /// <summary>
  /// Creates the record of an original whose pages are already known, so it is
  /// <see cref="SourceFileStatus.Ready"/> at once. <paramref name="pageCount"/> is <c>null</c> for a
  /// format without fixed pages.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
  /// <exception cref="ArgumentException">A text argument is blank or <paramref name="contentHash"/> is not a SHA-256 hex string.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sizeBytes"/> or <paramref name="pageCount"/> is out of range.</exception>
  public static SourceFile CreateOriginal(Identity id, string blobKey, string fileName, string contentType, long sizeBytes, string contentHash, int? pageCount)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

    return Create(id, blobKey, fileName, contentType, sizeBytes, contentHash, pageCount, convertedFromId: null, SourceFileStatus.Ready);
  }

  /// <summary>
  /// Creates the record of a just-made PDF conversion of <paramref name="original"/> that still has to be
  /// split: it is <see cref="SourceFileStatus.Pending"/> and its page count is not known yet (CONV-1).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> or <paramref name="original"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="original"/> is itself a conversion or of a type that is not converted, or a text argument is invalid.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sizeBytes"/> is negative.</exception>
  public static SourceFile CreateConversion(Identity id, SourceFile original, string blobKey, long sizeBytes, string contentHash)
  {
    ArgumentNullException.ThrowIfNull(id);
    EnsureConvertible(original);

    return Create(id, blobKey, original.FileName, ContentTypes.Pdf, sizeBytes, contentHash, pageCount: null, original.Id, SourceFileStatus.Pending);
  }

  /// <summary>Creates the record of a PDF conversion of <paramref name="original"/> whose pages are already known, so it is <see cref="SourceFileStatus.Ready"/> at once.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> or <paramref name="original"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="original"/> is itself a conversion or of a type that is not converted, or a text argument is invalid.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sizeBytes"/> is negative or <paramref name="pageCount"/> is below 1.</exception>
  public static SourceFile CreateConversion(Identity id, SourceFile original, string blobKey, long sizeBytes, string contentHash, int pageCount)
  {
    ArgumentNullException.ThrowIfNull(id);
    EnsureConvertible(original);

    return Create(id, blobKey, original.FileName, ContentTypes.Pdf, sizeBytes, contentHash, pageCount, original.Id, SourceFileStatus.Ready);
  }

  /// <summary>Records how many pages or frames the split stage found. May be called again by a retried split.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageCount"/> is below 1.</exception>
  /// <exception cref="InvalidOperationException">The file is not <see cref="SourceFileStatus.Pending"/>.</exception>
  public void MarkSplit(int pageCount)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(pageCount, 1);
    EnsurePending();
    PageCount = pageCount;
  }

  /// <summary>Records that processing finished: sheets can now be made from the file.</summary>
  /// <exception cref="InvalidOperationException">The file is not <see cref="SourceFileStatus.Pending"/>.</exception>
  public void MarkReady()
  {
    EnsurePending();
    Status = SourceFileStatus.Ready;
  }

  /// <summary>Records that processing gave up on the file.</summary>
  /// <exception cref="InvalidOperationException">The file is not <see cref="SourceFileStatus.Pending"/>.</exception>
  public void MarkFailed()
  {
    EnsurePending();
    Status = SourceFileStatus.Failed;
  }

  private static void EnsureConvertible(SourceFile original)
  {
    ArgumentNullException.ThrowIfNull(original);
    if (original.IsConversion)
    {
      throw new ArgumentException("A conversion must be made from an original upload.", nameof(original));
    }

    if (!ContentTypes.NeedsConversion(original.ContentType))
    {
      throw new ArgumentException($"Files of type {original.ContentType} have pages of their own and are not converted.", nameof(original));
    }
  }

  private void EnsurePending()
  {
    if (Status != SourceFileStatus.Pending)
    {
      throw new InvalidOperationException($"Source file {Id} is {Status}, not {SourceFileStatus.Pending}.");
    }
  }

  private static SourceFile Create(Identity id, string blobKey, string fileName, string contentType, long sizeBytes, string contentHash, int? pageCount, Identity? convertedFromId, SourceFileStatus status)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(blobKey);
    ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
    ArgumentOutOfRangeException.ThrowIfNegative(sizeBytes);

    if (pageCount is not null)
    {
      ArgumentOutOfRangeException.ThrowIfLessThan(pageCount.Value, 1, nameof(pageCount));
    }

    if (contentHash is null || contentHash.Length != ContentHashLength || !contentHash.All(char.IsAsciiHexDigitLower))
    {
      throw new ArgumentException("The content hash must be a lowercase hex SHA-256.", nameof(contentHash));
    }

    return new SourceFile
    {
      Id = id,
      BlobKey = blobKey,
      FileName = fileName.Length > MaxFileNameLength ? fileName[..MaxFileNameLength] : fileName,
      ContentType = contentType,
      SizeBytes = sizeBytes,
      ContentHash = contentHash,
      PageCount = pageCount,
      ConvertedFromId = convertedFromId,
      Status = status,
    };
  }
}