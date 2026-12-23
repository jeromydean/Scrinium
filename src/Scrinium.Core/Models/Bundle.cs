using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// An ordered group of sheets that people treat as one document. The bundle has a stable id that
/// doesn't change when sheets move in or out of it. It holds the document number and the ACL: every
/// sheet of the bundle is visible to its tokens, or none is.
/// </summary>
public sealed class Bundle
{
  private Bundle() { }

  /// <summary>The bundle id.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>The number people can say out loud ("document 10423"). Numbers are never reused.</summary>
  public long DocumentNumber { get; private set; }

  /// <summary>When the bundle was created.</summary>
  public DateTimeOffset CreatedAt { get; private set; }

  /// <summary>The principal whose upload created the bundle (for a promote, the promoted sheet's uploader).</summary>
  public Identity CreatedBy { get; private set; } = default!;

  /// <summary>When a sheet was last added to the bundle or moved in or out of it.</summary>
  public DateTimeOffset UpdatedAt { get; private set; }

  /// <summary>The principal tokens of the bundle's ACL rows. Not stored on the row; loaded by the repository.</summary>
  public IReadOnlyList<string> AllowedAccessTokens { get; private set; } = [];

  /// <summary>The bundle's ACL entries with their levels. Not stored on the row; loaded by the repository.</summary>
  public IReadOnlyList<AccessEntry> AccessEntries { get; private set; } = [];

  /// <summary>Creates a bundle; <see cref="UpdatedAt"/> starts at <paramref name="createdAt"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> or <paramref name="createdBy"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="documentNumber"/> is below 1.</exception>
  public static Bundle Create(Identity id, long documentNumber, DateTimeOffset createdAt, Identity createdBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(createdBy);
    ArgumentOutOfRangeException.ThrowIfLessThan(documentNumber, 1);

    return new Bundle
    {
      Id = id,
      DocumentNumber = documentNumber,
      CreatedAt = createdAt,
      CreatedBy = createdBy,
      UpdatedAt = createdAt,
    };
  }

  /// <summary>Records that the bundle's sheets changed at <paramref name="at"/>.</summary>
  public void Touch(DateTimeOffset at)
  {
    UpdatedAt = at;
  }

  /// <summary>Sets the entries loaded from the bundle's ACL rows, and their tokens.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
  public void SetAccess(IEnumerable<AccessEntry> entries)
  {
    ArgumentNullException.ThrowIfNull(entries);
    AccessEntries = entries.ToList().AsReadOnly();
    AllowedAccessTokens = AccessEntries.Select(e => e.Token).ToList().AsReadOnly();
  }
}