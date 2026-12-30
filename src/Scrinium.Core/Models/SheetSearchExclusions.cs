namespace Scrinium.Core.Models;

/// <summary>
/// The values a search leaves out (SEARCH-23), one list per filter that can. A document with any of them doesn't match, judged as a
/// whole: leaving out PDF leaves out a document with any PDF file.
/// </summary>
public sealed record SheetSearchExclusions
{
  /// <summary>Nothing left out.</summary>
  public static SheetSearchExclusions None { get; } = new();

  /// <summary>Content types of the original files.</summary>
  public IReadOnlyList<string> ContentTypes { get; init; } = [];

  /// <summary>Exact author names.</summary>
  public IReadOnlyList<string> AuthorNames { get; init; } = [];

  /// <summary>Uploader principal ids (GUID strings).</summary>
  public IReadOnlyList<string> UploadedBy { get; init; } = [];

  /// <summary>Document type ids.</summary>
  public IReadOnlyList<Guid> DocumentTypeIds { get; init; } = [];

  /// <summary>Whether documents without a type are left out (<c>excludeDocumentType=none</c>).</summary>
  public bool Untyped { get; init; }

  /// <summary>Tag ids.</summary>
  public IReadOnlyList<Guid> TagIds { get; init; } = [];

  /// <summary>Whether documents without tags are left out (<c>excludeTag=none</c>).</summary>
  public bool Untagged { get; init; }

  /// <summary>Status ids.</summary>
  public IReadOnlyList<Guid> StatusIds { get; init; } = [];

  /// <summary>Status categories, each standing for all its statuses. One without statuses leaves nothing out.</summary>
  public IReadOnlyList<StatusCategory> StatusCategories { get; init; } = [];

  /// <summary>Whether documents without a status are left out (<c>excludeStatus=none</c>).</summary>
  public bool NoStatus { get; init; }

  /// <summary>Principal ids of assignees.</summary>
  public IReadOnlyList<Guid> AssignedToIds { get; init; } = [];

  /// <summary>Whether documents assigned to nobody are left out (<c>excludeAssignedTo=none</c>).</summary>
  public bool Unassigned { get; init; }
}