using Scrinium.Core.Metadata;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// A tag from the list a Records manager keeps (POC-5). Documents carry tags by id (<see cref="BundleTag"/>),
/// so renaming or recolouring one changes no document and re-indexes nothing.
/// </summary>
public sealed class Tag : IListDefinition
{
  private Tag()
  {
  }

  /// <inheritdoc />
  public Identity Id { get; private set; } = null!; // Set by Create and by EF Core.

  /// <inheritdoc />
  public string Name { get; private set; } = string.Empty;

  /// <inheritdoc />
  public string NameKey { get; private set; } = string.Empty;

  /// <summary>The tag's kind, fixed at creation (POC-5b).</summary>
  public TagKind Kind { get; private set; } = TagKind.Tag;

  /// <summary>Whether this is an Access tag.</summary>
  public bool IsAccess => Kind == TagKind.Access;

  /// <summary>The tag's colour from the fixed palette.</summary>
  public TagColor Color { get; private set; }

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

  /// <summary>Creates an active tag of <paramref name="kind"/>; the name and description are trimmed. The kind never changes afterwards.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentException">The name or description breaks <see cref="TagRules"/>, the colour isn't in the palette, or the kind is unknown.</exception>
  public static Tag Create(Identity id, string name, TagColor color, string? description, DateTimeOffset at, Identity createdBy, TagKind kind = TagKind.Tag)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(createdBy);
    if (!Enum.IsDefined(kind))
    {
      throw new ArgumentException("Unknown tag kind.", nameof(kind));
    }

    Tag tag = new() { Id = id, CreatedAt = at, CreatedBy = createdBy, Kind = kind };
    tag.Change(name, color, description);
    return tag;
  }

  /// <summary>Changes the name, colour and description; the name and description are trimmed.</summary>
  /// <exception cref="ArgumentException">The name or description breaks <see cref="TagRules"/>, or the colour isn't in the palette.</exception>
  public void Change(string name, TagColor color, string? description)
  {
    if (TagRules.ValidateName(name) is { } nameError)
    {
      throw new ArgumentException(nameError, nameof(name));
    }

    if (TagRules.ValidateDescription(description) is { } descriptionError)
    {
      throw new ArgumentException(descriptionError, nameof(description));
    }

    if (!Enum.IsDefined(color))
    {
      throw new ArgumentException(TagRules.BadColorMessage, nameof(color));
    }

    Name = name.Trim();
    NameKey = ListText.KeyOf(name);
    Color = color;
    Description = ListText.Normalize(description);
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