using Scrinium.Core.Metadata;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// A status from the shared list a Records manager keeps (WORK-1), e.g. "Approved". Each document type picks its own
/// statuses from the list (<see cref="DocumentType.StatusIds"/>), and a bundle has at most one of them.
/// </summary>
public sealed class Status : IListDefinition
{
  private Status()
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

  /// <summary>What the status means. The index holds only the status id, so changing this re-indexes nothing.</summary>
  public StatusCategory Category { get; private set; }

  /// <inheritdoc />
  public DateTimeOffset CreatedAt { get; private set; }

  /// <inheritdoc />
  public Identity CreatedBy { get; private set; } = null!; // Set by Create and by EF Core.

  /// <inheritdoc />
  public DateTimeOffset? ArchivedAt { get; private set; }

  /// <inheritdoc />
  public bool IsArchived => ArchivedAt is not null;

  /// <summary>Creates an active status; the name and description are trimmed.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentException">A value breaks <see cref="StatusRules"/>.</exception>
  public static Status Create(Identity id, string name, StatusCategory category, string? description, DateTimeOffset at, Identity createdBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(createdBy);
    Status status = new() { Id = id, CreatedAt = at, CreatedBy = createdBy };
    status.Change(name, category, description);
    return status;
  }

  /// <summary>Changes the name, category and description; the texts are trimmed.</summary>
  /// <exception cref="ArgumentException">A value breaks <see cref="StatusRules"/>.</exception>
  public void Change(string name, StatusCategory category, string? description)
  {
    if (StatusRules.ValidateName(name) is { } nameError)
    {
      throw new ArgumentException(nameError, nameof(name));
    }

    if (StatusRules.ValidateDescription(description) is { } descriptionError)
    {
      throw new ArgumentException(descriptionError, nameof(description));
    }

    if (!Enum.IsDefined(category))
    {
      throw new ArgumentException(StatusRules.BadCategoryMessage, nameof(category));
    }

    Name = name.Trim();
    NameKey = ListText.KeyOf(name);
    Description = ListText.Normalize(description);
    Category = category;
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