using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Metadata;

/// <summary>
/// An entry of one of the lists a Records manager keeps (POC-5): a tag or a document type. Names are unique
/// ignoring case, archived entries included; archived entries leave the pickers but stay on their documents.
/// </summary>
public interface IListDefinition
{
  /// <summary>The entry's id.</summary>
  Identity Id { get; }

  /// <summary>The name people see, trimmed.</summary>
  string Name { get; }

  /// <summary>The name upper-cased (invariant culture), unique in the list.</summary>
  string NameKey { get; }

  /// <summary>An optional description.</summary>
  string? Description { get; }

  /// <summary>When it was created.</summary>
  DateTimeOffset CreatedAt { get; }

  /// <summary>Who created it.</summary>
  Identity CreatedBy { get; }

  /// <summary>When it was archived, or <c>null</c> while it is active.</summary>
  DateTimeOffset? ArchivedAt { get; }

  /// <summary><c>true</c> when archived.</summary>
  bool IsArchived { get; }

  /// <summary>Archives the entry at <paramref name="at"/>; archiving an archived entry keeps its first date.</summary>
  void Archive(DateTimeOffset at);

  /// <summary>Makes the entry active again.</summary>
  void Restore();
}