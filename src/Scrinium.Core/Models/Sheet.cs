using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One page or frame of a source file. A root sheet (<see cref="ParentSheetId"/> is <c>null</c>)
/// starts a bundle; a child sheet belongs to the bundle of its root. Hierarchies are one level deep.
/// </summary>
public sealed class Sheet
{
  /// <summary>The maximum length of <see cref="UploadedBy"/> (matches the database column).</summary>
  public const int MaxUploadedByLength = 255;

  private Sheet() { }

  /// <summary>The sheet id. For a root sheet this is also the id of its bundle.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>The root sheet this sheet belongs to, or <c>null</c> when this sheet is a root.</summary>
  public Identity? ParentSheetId { get; private set; }

  /// <summary>The position in the bundle: 0 for a root sheet, 1 and up for its children.</summary>
  public int SequenceNumber { get; private set; }

  /// <summary>The source file whose page or frame this sheet shows.</summary>
  public Identity SourceFileId { get; private set; } = default!;

  /// <summary>The 0-based page or frame index within the source file.</summary>
  public int SourceIndex { get; private set; }

  /// <summary>
  /// The bundle's document number, which people can say out loud ("document 10423"). Set on root
  /// sheets only; <c>null</c> on children. Numbers are never reused.
  /// </summary>
  public long? DocumentNumber { get; private set; }

  /// <summary>
  /// When this page entered Scrinium as this sheet. Every new sheet has one; <c>null</c> only for
  /// sheets stored before upload facts were recorded.
  /// </summary>
  public DateTimeOffset? UploadedAt { get; private set; }

  /// <summary>
  /// The subject of the user who uploaded this sheet. Every new sheet has one; <c>null</c> only for
  /// sheets stored before upload facts were recorded.
  /// </summary>
  public string? UploadedBy { get; private set; }

  /// <summary>
  /// The principal tokens from this sheet's own ACL rows. Only root sheets have ACL rows, so this is
  /// empty for a child; a child's access is always decided by its root. Loaded by the repository.
  /// </summary>
  public IReadOnlyList<string> AllowedAccessTokens { get; private set; } = [];

  /// <summary>
  /// The text of this sheet's page, from <see cref="Models.PageText"/>: <c>null</c> when not extracted
  /// yet, empty when the page has no text. Not stored on the sheet; loaded by the repository.
  /// </summary>
  public string? PageText { get; private set; }

  /// <summary><c>true</c> when this sheet starts a bundle.</summary>
  public bool IsRoot => ParentSheetId is null;

  /// <summary><c>true</c> when this sheet belongs to another sheet's bundle.</summary>
  public bool IsChild => ParentSheetId is not null;

  /// <summary>The id of the bundle this sheet is in: its own id for a root, its parent's otherwise.</summary>
  public Identity RootId => ParentSheetId ?? Id;

  /// <summary>Creates a root sheet, which starts a new bundle.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="uploadedBy"/> is blank or too long.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="documentNumber"/> is below 1 or <paramref name="sourceIndex"/> is negative.</exception>
  public static Sheet CreateRoot(Identity id, long documentNumber, Identity sourceFileId, int sourceIndex, DateTimeOffset uploadedAt, string uploadedBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfLessThan(documentNumber, 1);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ValidateUploadedBy(uploadedBy);

    return new Sheet
    {
      Id = id,
      ParentSheetId = null,
      SequenceNumber = 0,
      SourceFileId = sourceFileId,
      SourceIndex = sourceIndex,
      DocumentNumber = documentNumber,
      UploadedAt = uploadedAt,
      UploadedBy = uploadedBy,
    };
  }

  /// <summary>Creates a child sheet in the bundle of <paramref name="root"/>.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="root"/> is not a root sheet, or <paramref name="uploadedBy"/> is blank or too long.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sequenceNumber"/> is below 1 or <paramref name="sourceIndex"/> is negative.</exception>
  public static Sheet CreateChild(Identity id, Sheet root, int sequenceNumber, Identity sourceFileId, int sourceIndex, DateTimeOffset uploadedAt, string uploadedBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(root);
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfLessThan(sequenceNumber, 1);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);
    ValidateUploadedBy(uploadedBy);

    if (!root.IsRoot)
    {
      throw new ArgumentException("The parent must be a root sheet.", nameof(root));
    }

    return new Sheet
    {
      Id = id,
      ParentSheetId = root.Id,
      SequenceNumber = sequenceNumber,
      SourceFileId = sourceFileId,
      SourceIndex = sourceIndex,
      UploadedAt = uploadedAt,
      UploadedBy = uploadedBy,
    };
  }

  /// <summary>
  /// Turns this child sheet into a root sheet that starts its own bundle, numbered
  /// <paramref name="documentNumber"/>. Upload facts are kept.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="documentNumber"/> is below 1.</exception>
  /// <exception cref="InvalidOperationException">This sheet is already a root.</exception>
  public void Promote(long documentNumber)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(documentNumber, 1);

    if (IsRoot)
    {
      throw new InvalidOperationException("The sheet is already a root.");
    }

    ParentSheetId = null;
    SequenceNumber = 0;
    DocumentNumber = documentNumber;
  }

  /// <summary>
  /// Turns this root sheet into a child of <paramref name="newRoot"/>. Its document number is retired
  /// (cleared); upload facts are kept. The caller must make sure this sheet has no children first
  /// (that needs the database).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="newRoot"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="newRoot"/> is this sheet or is not a root.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sequenceNumber"/> is below 1.</exception>
  /// <exception cref="InvalidOperationException">This sheet is already a child.</exception>
  public void Demote(Sheet newRoot, int sequenceNumber)
  {
    ArgumentNullException.ThrowIfNull(newRoot);
    ArgumentOutOfRangeException.ThrowIfLessThan(sequenceNumber, 1);

    if (IsChild)
    {
      throw new InvalidOperationException("The sheet is already a child.");
    }

    if (newRoot.Id == Id)
    {
      throw new ArgumentException("A sheet cannot be demoted under itself.", nameof(newRoot));
    }

    if (!newRoot.IsRoot)
    {
      throw new ArgumentException("The new parent must be a root sheet.", nameof(newRoot));
    }

    ParentSheetId = newRoot.Id;
    SequenceNumber = sequenceNumber;
    DocumentNumber = null;
    AllowedAccessTokens = [];
  }

  /// <summary>Moves this child sheet to another position within its bundle.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sequenceNumber"/> is below 1.</exception>
  /// <exception cref="InvalidOperationException">This sheet is a root (always position 0).</exception>
  public void MoveTo(int sequenceNumber)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(sequenceNumber, 1);

    if (IsRoot)
    {
      throw new InvalidOperationException("A root sheet is always at position 0.");
    }

    SequenceNumber = sequenceNumber;
  }

  /// <summary>Sets the tokens loaded from this sheet's ACL rows.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public void SetAllowedAccessTokens(IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    AllowedAccessTokens = tokens.ToList().AsReadOnly();
  }

  /// <summary>Sets the text loaded for this sheet's page; <c>null</c> means not extracted yet.</summary>
  public void SetPageText(string? text)
  {
    PageText = text;
  }

  private static void ValidateUploadedBy(string uploadedBy)
  {
    if (string.IsNullOrWhiteSpace(uploadedBy))
    {
      throw new ArgumentException("The uploader cannot be blank.", nameof(uploadedBy));
    }

    if (uploadedBy.Length > MaxUploadedByLength)
    {
      throw new ArgumentException($"The uploader cannot be longer than {MaxUploadedByLength} characters.", nameof(uploadedBy));
    }
  }
}