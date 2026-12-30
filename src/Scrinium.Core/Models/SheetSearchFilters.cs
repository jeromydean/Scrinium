namespace Scrinium.Core.Models;

/// <summary>
/// The structured filters of a search, already parsed and checked. Every filter is optional; different
/// filters must all match, and the values of one repeatable filter are alternatives, except tags under <see cref="TagMatchMode.All"/>.
/// </summary>
public sealed record SheetSearchFilters
{
  /// <summary>No filters.</summary>
  public static SheetSearchFilters None { get; } = new();

  /// <summary>Bundle document numbers, any of which matches.</summary>
  public IReadOnlyList<long> DocumentNumbers { get; init; } = [];

  /// <summary>Content types of the original file, any of which matches.</summary>
  public IReadOnlyList<string> ContentTypes { get; init; } = [];

  /// <summary>Words that must all occur in the file name, or <c>null</c>.</summary>
  public string? FileName { get; init; }

  /// <summary>Words that must all occur in the file's author, or <c>null</c>.</summary>
  public string? Author { get; init; }

  /// <summary>Exact author names, any of which matches (UI-46).</summary>
  public IReadOnlyList<string> AuthorNames { get; init; } = [];

  /// <summary>The first day (in the request's time zone, SEARCH-6) the file may have been created on, or <c>null</c>.</summary>
  public DateOnly? CreatedFrom { get; init; }

  /// <summary>The last day (inclusive, in the request's time zone) the file may have been created on, or <c>null</c>.</summary>
  public DateOnly? CreatedTo { get; init; }

  /// <summary>The first day (in the request's time zone, SEARCH-6) the sheet may have been uploaded on, or <c>null</c>.</summary>
  public DateOnly? UploadedFrom { get; init; }

  /// <summary>The last day (inclusive, in the request's time zone) the sheet may have been uploaded on, or <c>null</c>.</summary>
  public DateOnly? UploadedTo { get; init; }

  /// <summary>Uploader principal ids (GUID strings), any of which matches.</summary>
  public IReadOnlyList<string> UploadedBy { get; init; } = [];

  /// <summary>Exact file metadata pairs, any of which matches.</summary>
  public IReadOnlyList<MetadataEntry> FileMeta { get; init; } = [];

  /// <summary>Document type ids, any of which matches (POC-5). Combined with <see cref="IncludeUntyped"/> by OR.</summary>
  public IReadOnlyList<Guid> DocumentTypeIds { get; init; } = [];

  /// <summary>Whether documents without a type match too (the API's <c>documentType=none</c>).</summary>
  public bool IncludeUntyped { get; init; }

  /// <summary>Tag ids (POC-5), combined as <see cref="TagMode"/> says.</summary>
  public IReadOnlyList<Guid> TagIds { get; init; } = [];

  /// <summary>Whether a document needs any or all of <see cref="TagIds"/> (SEARCH-23).</summary>
  public TagMatchMode TagMode { get; init; } = TagMatchMode.Any;

  /// <summary>Whether documents without tags of any kind match too (the API's <c>tag=none</c>, SEARCH-23).</summary>
  public bool IncludeUntagged { get; init; }

  /// <summary>The values to leave out (SEARCH-23).</summary>
  public SheetSearchExclusions Excluded { get; init; } = SheetSearchExclusions.None;

  /// <summary>
  /// "Routed to me" (POC-5b, the API's <c>routedToMe=true</c>): only documents carrying an Access tag the caller's
  /// groups may remove. The API turns it into <see cref="RoutedTagIds"/>.
  /// </summary>
  public bool RoutedToMe { get; init; }

  /// <summary>The Access tags "Routed to me" stands for, any of which matches; AND'd with <see cref="TagIds"/>. Set by the API, never parsed.</summary>
  public IReadOnlyList<Guid> RoutedTagIds { get; init; } = [];

  /// <summary>Status ids, any of which matches (WORK-1). Combined with <see cref="StatusCategories"/> and <see cref="IncludeNoStatus"/> by OR.</summary>
  public IReadOnlyList<Guid> StatusIds { get; init; } = [];

  /// <summary>Status categories, any of which matches (WORK-1): each stands for all its statuses.</summary>
  public IReadOnlyList<StatusCategory> StatusCategories { get; init; } = [];

  /// <summary>Whether documents without a status match too (the API's <c>status=none</c>).</summary>
  public bool IncludeNoStatus { get; init; }

  /// <summary>Principal ids of assignees, any of which matches (WORK-1). Combined with <see cref="IncludeUnassigned"/> by OR.</summary>
  public IReadOnlyList<Guid> AssignedToIds { get; init; } = [];

  /// <summary>Whether documents assigned to nobody match too (the API's <c>assignedTo=none</c>).</summary>
  public bool IncludeUnassigned { get; init; }

  /// <summary>The document date filter (WORK-1).</summary>
  public DayFilter DocumentDate { get; init; } = DayFilter.Any;

  /// <summary>The due date filter (WORK-1). Its named choices except <see cref="DayChoice.None"/> leave out closed documents; a range doesn't.</summary>
  public DayFilter Due { get; init; } = DayFilter.Any;

  /// <summary>The expiry date filter (WORK-1). Closed documents count: a signed contract still expires.</summary>
  public DayFilter Expires { get; init; } = DayFilter.Any;
}