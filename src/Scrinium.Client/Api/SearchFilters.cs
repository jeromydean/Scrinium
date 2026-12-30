namespace Scrinium.Client.Api;

/// <summary>
/// The structured filters of a search, sent as query parameters of <c>GET /api/search</c>. Every filter
/// is optional; different filters must all match, and the values of one list are alternatives. The
/// server accepts at most 20 values per list and 200 characters per value.
/// </summary>
public sealed record SearchFilters
{
  /// <summary>No filters.</summary>
  public static SearchFilters None { get; } = new();

  /// <summary>Document numbers (<c>documentNumber</c>).</summary>
  public IReadOnlyList<long> DocumentNumbers { get; init; } = [];

  /// <summary>Content types of the original file (<c>contentType</c>).</summary>
  public IReadOnlyList<string> ContentTypes { get; init; } = [];

  /// <summary>Words that must all occur in the file name (<c>fileName</c>), or <c>null</c>.</summary>
  public string? FileName { get; init; }

  /// <summary>Exact author names (<c>authorName</c>, UI-46), any of which matches.</summary>
  public IReadOnlyList<string> AuthorNames { get; init; } = [];

  /// <summary>The first day the file may have been created on (<c>createdFrom</c>), or <c>null</c>.</summary>
  public DateOnly? CreatedFrom { get; init; }

  /// <summary>The last day the file may have been created on (<c>createdTo</c>), or <c>null</c>.</summary>
  public DateOnly? CreatedTo { get; init; }

  /// <summary>The first day the sheet may have been uploaded on (<c>uploadedFrom</c>), or <c>null</c>.</summary>
  public DateOnly? UploadedFrom { get; init; }

  /// <summary>The last day the sheet may have been uploaded on (<c>uploadedTo</c>), or <c>null</c>.</summary>
  public DateOnly? UploadedTo { get; init; }

  /// <summary>Uploader principal ids (<c>uploadedBy</c>).</summary>
  public IReadOnlyList<string> UploadedBy { get; init; } = [];

  /// <summary>Exact file metadata pairs (<c>fileMeta</c>, sent as <c>key=value</c>).</summary>
  public IReadOnlyList<KeyValuePair<string, string>> FileMeta { get; init; } = [];

  /// <summary>Document type ids (<c>documentType</c>), any of which matches; OR'd with <see cref="IncludeUntyped"/>.</summary>
  public IReadOnlyList<Guid> DocumentTypeIds { get; init; } = [];

  /// <summary>Whether documents without a type match too (<c>documentType=none</c>).</summary>
  public bool IncludeUntyped { get; init; }

  /// <summary>Tag ids (<c>tag</c>), any of which matches unless <see cref="AllTags"/>.</summary>
  public IReadOnlyList<Guid> TagIds { get; init; } = [];

  /// <summary>Whether a document needs every tag of <see cref="TagIds"/> (<c>tagMode=all</c>, SEARCH-23).</summary>
  public bool AllTags { get; init; }

  /// <summary>Whether documents without tags match too (<c>tag=none</c>, SEARCH-23).</summary>
  public bool IncludeUntagged { get; init; }

  /// <summary>Only documents carrying an Access tag the caller's groups may remove (POC-5b, <c>routedToMe=true</c>).</summary>
  public bool RoutedToMe { get; init; }

  /// <summary>Status ids (<c>status</c>, WORK-1), any of which matches; OR'd with <see cref="StatusCategories"/> and <see cref="IncludeNoStatus"/>.</summary>
  public IReadOnlyList<Guid> StatusIds { get; init; } = [];

  /// <summary>Status categories (<c>statusCategory</c>, WORK-1), any status of which matches.</summary>
  public IReadOnlyList<string> StatusCategories { get; init; } = [];

  /// <summary>Whether documents without a status match too (<c>status=none</c>).</summary>
  public bool IncludeNoStatus { get; init; }

  /// <summary>Principal ids the document may be assigned to (<c>assignedTo</c>, WORK-1); OR'd with <see cref="IncludeUnassigned"/>.</summary>
  public IReadOnlyList<string> AssignedTo { get; init; } = [];

  /// <summary>Whether documents assigned to nobody match too (<c>assignedTo=none</c>).</summary>
  public bool IncludeUnassigned { get; init; }

  /// <summary>The due date (<c>due</c>, <c>dueFrom</c>, <c>dueTo</c>, WORK-1).</summary>
  public DaySelection Due { get; init; } = DaySelection.None;

  /// <summary>The expiry date (<c>expires</c>, <c>expiresFrom</c>, <c>expiresTo</c>, WORK-1).</summary>
  public DaySelection Expires { get; init; } = DaySelection.None;

  /// <summary>The document date (<c>documentDate</c>, <c>documentDateFrom</c>, <c>documentDateTo</c>, WORK-1).</summary>
  public DaySelection DocumentDate { get; init; } = DaySelection.None;

  /// <summary>The values left out (SEARCH-23).</summary>
  public SearchExclusions Excluded { get; init; } = SearchExclusions.None;
}