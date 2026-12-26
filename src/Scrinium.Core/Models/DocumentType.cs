using Scrinium.Core.Metadata;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// A document type from the flat list a Records manager keeps (POC-5). A bundle has at most one, stored as its
/// id, so a hierarchy could come later without changing stored data.
/// </summary>
public sealed class DocumentType : IListDefinition
{
  private DocumentType()
  {
  }

  /// <inheritdoc />
  public Identity Id { get; private set; } = null!; // Set by Create and by EF Core.

  /// <inheritdoc />
  public string Name { get; private set; } = string.Empty;

  /// <inheritdoc />
  public string NameKey { get; private set; } = string.Empty;

  /// <inheritdoc />
  public string? Description { get; private set; }

  /// <inheritdoc />
  public DateTimeOffset CreatedAt { get; private set; }

  /// <inheritdoc />
  public Identity CreatedBy { get; private set; } = null!; // Set by Create and by EF Core.

  /// <inheritdoc />
  public DateTimeOffset? ArchivedAt { get; private set; }

  /// <inheritdoc />
  public bool IsArchived => ArchivedAt is not null;

  /// <summary>The statuses its documents can have, in order; the first is the starting status (WORK-1). Not stored on the row; loaded by the repository.</summary>
  public IReadOnlyList<Identity> StatusIds { get; private set; } = [];

  /// <summary>Creates an active document type; the name and description are trimmed.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentException">The name or description breaks <see cref="DocumentTypeRules"/>.</exception>
  public static DocumentType Create(Identity id, string name, string? description, DateTimeOffset at, Identity createdBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(createdBy);
    DocumentType type = new() { Id = id, CreatedAt = at, CreatedBy = createdBy };
    type.Change(name, description);
    return type;
  }

  /// <summary>Changes the name and description; both are trimmed.</summary>
  /// <exception cref="ArgumentException">The name or description breaks <see cref="DocumentTypeRules"/>.</exception>
  public void Change(string name, string? description)
  {
    if (DocumentTypeRules.ValidateName(name) is { } nameError)
    {
      throw new ArgumentException(nameError, nameof(name));
    }

    if (DocumentTypeRules.ValidateDescription(description) is { } descriptionError)
    {
      throw new ArgumentException(descriptionError, nameof(description));
    }

    Name = name.Trim();
    NameKey = ListText.KeyOf(name);
    Description = ListText.Normalize(description);
  }

  /// <summary>Sets the type's statuses, in order. Documents that have the type keep the status they have.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="statusIds"/> is null.</exception>
  /// <exception cref="ArgumentException">The list breaks <see cref="StatusRules.ValidateTypeStatuses"/>.</exception>
  public void SetStatuses(IEnumerable<Identity> statusIds)
  {
    ArgumentNullException.ThrowIfNull(statusIds);
    List<Identity> ids = statusIds.ToList();
    if (StatusRules.ValidateTypeStatuses(ids) is { } error)
    {
      throw new ArgumentException(error, nameof(statusIds));
    }

    StatusIds = ids.AsReadOnly();
  }

  /// <inheritdoc />
  public void Archive(DateTimeOffset at)
  {
    ArchivedAt ??= at;
  }

  /// <inheritdoc />
  public void Restore()
  {
    ArchivedAt = null;
  }
}