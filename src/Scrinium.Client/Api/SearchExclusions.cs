namespace Scrinium.Client.Api;

/// <summary>The values a search leaves out (SEARCH-23), sent as the <c>exclude…</c> parameters. Each works like its twin in <see cref="SearchFilters"/>.</summary>
public sealed record SearchExclusions
{
  /// <summary>Nothing left out.</summary>
  public static SearchExclusions None { get; } = new();

  /// <summary>Content types (<c>excludeContentType</c>).</summary>
  public IReadOnlyList<string> ContentTypes { get; init; } = [];

  /// <summary>Exact author names (<c>excludeAuthorName</c>).</summary>
  public IReadOnlyList<string> AuthorNames { get; init; } = [];

  /// <summary>Uploader principal ids (<c>excludeUploadedBy</c>).</summary>
  public IReadOnlyList<string> UploadedBy { get; init; } = [];

  /// <summary>Document type ids (<c>excludeDocumentType</c>).</summary>
  public IReadOnlyList<Guid> DocumentTypeIds { get; init; } = [];

  /// <summary>Whether documents without a type are left out (<c>excludeDocumentType=none</c>).</summary>
  public bool Untyped { get; init; }

  /// <summary>Tag ids (<c>excludeTag</c>).</summary>
  public IReadOnlyList<Guid> TagIds { get; init; } = [];

  /// <summary>Whether documents without tags are left out (<c>excludeTag=none</c>).</summary>
  public bool Untagged { get; init; }

  /// <summary>Status ids (<c>excludeStatus</c>).</summary>
  public IReadOnlyList<Guid> StatusIds { get; init; } = [];

  /// <summary>Status categories (<c>excludeStatusCategory</c>).</summary>
  public IReadOnlyList<string> StatusCategories { get; init; } = [];

  /// <summary>Whether documents without a status are left out (<c>excludeStatus=none</c>).</summary>
  public bool NoStatus { get; init; }

  /// <summary>Principal ids of assignees (<c>excludeAssignedTo</c>).</summary>
  public IReadOnlyList<string> AssignedTo { get; init; } = [];

  /// <summary>Whether documents assigned to nobody are left out (<c>excludeAssignedTo=none</c>).</summary>
  public bool Unassigned { get; init; }
}