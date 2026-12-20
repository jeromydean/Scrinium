using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// An ordered group of sheets that people treat as one document. The bundle has a stable id that
/// doesn't change when sheets move in or out of it. It holds the document number and the ACL: every
/// sheet of the bundle is visible to its tokens, or none is.
/// </summary>
public sealed class Bundle
{
  /// <summary>The maximum length of <see cref="CreatedBy"/> (matches the database column).</summary>
  public const int MaxCreatedByLength = 255;

  private Bundle() { }

  /// <summary>The bundle id.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>The number people can say out loud ("document 10423"). Numbers are never reused.</summary>
  public long DocumentNumber { get; private set; }

  /// <summary>When the bundle was created.</summary>
  public DateTimeOffset CreatedAt { get; private set; }

  /// <summary>The subject of the user whose upload or promote created the bundle.</summary>
  public string CreatedBy { get; private set; } = string.Empty;

  /// <summary>When a sheet was last added to the bundle or moved in or out of it.</summary>
  public DateTimeOffset UpdatedAt { get; private set; }

  /// <summary>The principal tokens of the bundle's ACL rows. Not stored on the row; loaded by the repository.</summary>
  public IReadOnlyList<string> AllowedAccessTokens { get; private set; } = [];

  /// <summary>Creates a bundle; <see cref="UpdatedAt"/> starts at <paramref name="createdAt"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="documentNumber"/> is below 1.</exception>
  /// <exception cref="ArgumentException"><paramref name="createdBy"/> is blank or too long.</exception>
  public static Bundle Create(Identity id, long documentNumber, DateTimeOffset createdAt, string createdBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentOutOfRangeException.ThrowIfLessThan(documentNumber, 1);
    if (string.IsNullOrWhiteSpace(createdBy))
    {
      throw new ArgumentException("The creator cannot be blank.", nameof(createdBy));
    }

    if (createdBy.Length > MaxCreatedByLength)
    {
      throw new ArgumentException($"The creator cannot be longer than {MaxCreatedByLength} characters.", nameof(createdBy));
    }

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

  /// <summary>Sets the tokens loaded from the bundle's ACL rows.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public void SetAllowedAccessTokens(IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    AllowedAccessTokens = tokens.ToList().AsReadOnly();
  }
}