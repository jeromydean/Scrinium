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

  /// <summary>Words that must all occur in the file's author (<c>author</c>), or <c>null</c>.</summary>
  public string? Author { get; init; }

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
}