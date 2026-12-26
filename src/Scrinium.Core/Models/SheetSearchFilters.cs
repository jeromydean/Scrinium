namespace Scrinium.Core.Models;

/// <summary>
/// The structured filters of a search, already parsed and checked. Every filter is optional; different
/// filters must all match, and the values of one repeatable filter are alternatives.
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

  /// <summary>Tag ids, any of which matches (POC-5).</summary>
  public IReadOnlyList<Guid> TagIds { get; init; } = [];

  /// <summary>
  /// "Routed to me" (POC-5b, the API's <c>routedToMe=true</c>): only documents carrying an Access tag the caller's
  /// groups may remove. The API turns it into <see cref="RoutedTagIds"/>.
  /// </summary>
  public bool RoutedToMe { get; init; }

  /// <summary>The Access tags "Routed to me" stands for, any of which matches; AND'd with <see cref="TagIds"/>. Set by the API, never parsed.</summary>
  public IReadOnlyList<Guid> RoutedTagIds { get; init; } = [];
}