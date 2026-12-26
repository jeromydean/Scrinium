using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One page or frame of a source file, placed in a bundle. Every sheet of a bundle is equal: the
/// bundle's first page is simply the sheet with the lowest <see cref="Position"/>.
/// </summary>
public sealed class Sheet
{
  private Sheet() { }

  /// <summary>The sheet id.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>The bundle this sheet is in.</summary>
  public Identity BundleId { get; private set; } = default!;

  /// <summary>
  /// The sheet's place in its bundle. Positions are sparse (see <see cref="Ingestion.SheetPositions"/>):
  /// only their order matters, and a sheet leaving a bundle doesn't change the others.
  /// </summary>
  public long Position { get; private set; }

  /// <summary>The source file whose page or frame this sheet shows.</summary>
  public Identity SourceFileId { get; private set; } = default!;

  /// <summary>The 0-based page or frame index within the source file.</summary>
  public int SourceIndex { get; private set; }

  /// <summary>When this page entered Scrinium as this sheet.</summary>
  public DateTimeOffset UploadedAt { get; private set; }

  /// <summary>The principal (a user or a service) who uploaded this sheet.</summary>
  public Identity UploadedBy { get; private set; } = default!;

  /// <summary>
  /// The text of this sheet's page, from <see cref="Models.PageText"/>: <c>null</c> when not extracted
  /// yet, empty when the page has no text. Not stored on the sheet; loaded by the repository.
  /// </summary>
  public string? PageText { get; private set; }

  /// <summary>Where <see cref="PageText"/> came from; <c>null</c> exactly when <see cref="PageText"/> is. Loaded by the repository.</summary>
  public PageTextSource? PageTextSource { get; private set; }

  /// <summary>
  /// The barcodes on this sheet's page, from <see cref="PageBarcode"/>, in order; empty when it has none or they were not
  /// read yet. Not stored on the sheet; loaded by the repository.
  /// </summary>
  public IReadOnlyList<PageBarcode> Barcodes { get; private set; } = [];

  /// <summary>Creates a sheet at <paramref name="position"/> in <paramref name="bundleId"/>.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is below 1 or <paramref name="sourceIndex"/> is negative.</exception>
  public static Sheet Create(Identity id, Identity bundleId, long position, Identity sourceFileId, int sourceIndex, DateTimeOffset uploadedAt, Identity uploadedBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfLessThan(position, 1);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ArgumentNullException.ThrowIfNull(uploadedBy);

    return new Sheet
    {
      Id = id,
      BundleId = bundleId,
      Position = position,
      SourceFileId = sourceFileId,
      SourceIndex = sourceIndex,
      UploadedAt = uploadedAt,
      UploadedBy = uploadedBy,
    };
  }

  /// <summary>Moves this sheet to <paramref name="position"/> in <paramref name="bundleId"/> (its own bundle or another).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundleId"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is below 1.</exception>
  public void MoveTo(Identity bundleId, long position)
  {
    ArgumentNullException.ThrowIfNull(bundleId);
    ArgumentOutOfRangeException.ThrowIfLessThan(position, 1);

    BundleId = bundleId;
    Position = position;
  }

  /// <summary>Sets the text loaded for this sheet's page and where it came from; both <c>null</c> means not extracted yet.</summary>
  /// <exception cref="ArgumentException">Only one of <paramref name="text"/> and <paramref name="source"/> is null.</exception>
  public void SetPageText(string? text, PageTextSource? source)
  {
    if ((text is null) != (source is null))
    {
      throw new ArgumentException("A page text and its source are set or cleared together.", nameof(source));
    }

    PageText = text;
    PageTextSource = source;
  }

  /// <summary>Sets the barcodes loaded for this sheet's page.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="barcodes"/> is null.</exception>
  public void SetBarcodes(IReadOnlyList<PageBarcode> barcodes)
  {
    ArgumentNullException.ThrowIfNull(barcodes);
    Barcodes = barcodes;
  }
}