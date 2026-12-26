namespace Scrinium.API.Endpoints;

/// <summary>One search hit (one bundle, shown by its best-matching sheet) as the API returns it, with plain GUID ids.</summary>
/// <param name="SheetId">The matching sheet that represents the bundle.</param>
/// <param name="BundleId">The bundle the sheet belongs to.</param>
/// <param name="PageNumber">The sheet's 1-based page number in its bundle, or <c>null</c> when the sheet no longer exists.</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when it is unknown.</param>
/// <param name="FileName">The name of the file the sheet's page comes from, or <c>null</c>.</param>
/// <param name="ContentType">The content type of the original file, or <c>null</c>.</param>
/// <param name="UploadedAt">When the sheet was uploaded, or <c>null</c>.</param>
/// <param name="Snippet">The page text around the match in parts, or <c>null</c> when the page text didn't match.</param>
/// <param name="FileTitle">The file's own title from its metadata, or <c>null</c>.</param>
/// <param name="FileAuthor">The file's author from its metadata, or <c>null</c>.</param>
/// <param name="MatchingPages">
/// The bundle's matching pages in page order, at most <c>pages</c>; <c>null</c> when <c>pages</c> is 0 or
/// the query is blank (every page matches). A page that has left the bundle since it was indexed is left out.
/// </param>
/// <param name="MatchingPageCount">How many of the bundle's pages match, even above the cap; <c>null</c> when <c>pages</c> is 0.</param>
/// <param name="Title">The title a person gave the bundle (POC-5), or <c>null</c>; the client shows it before the file's title.</param>
/// <param name="DocumentType">The bundle's document type (POC-5), or <c>null</c>.</param>
/// <param name="Tags">The bundle's tags by name (POC-5); empty when it has none.</param>
/// <param name="PageCount">How many pages the bundle has (UI-30), or <c>null</c> when it is not indexed yet.</param>
public sealed record SearchHitResponse(
  Guid SheetId,
  Guid BundleId,
  int? PageNumber,
  long? DocumentNumber,
  string? FileName,
  string? ContentType,
  DateTimeOffset? UploadedAt,
  IReadOnlyList<SnippetPartResponse>? Snippet,
  string? FileTitle,
  string? FileAuthor,
  IReadOnlyList<MatchingPageResponse>? MatchingPages,
  long? MatchingPageCount,
  string? Title = null,
  SearchHitDocumentTypeResponse? DocumentType = null,
  IReadOnlyList<SearchHitTagResponse>? Tags = null,
  int? PageCount = null)
{
  /// <summary>The status (WORK-1), or <c>null</c>.</summary>
  public SearchHitStatusResponse? Status { get; init; }

  /// <summary>The user or group it is assigned to (WORK-1), or <c>null</c>.</summary>
  public SearchHitAssigneeResponse? AssignedTo { get; init; }

  /// <summary>The day the document is dated (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DocumentDate { get; init; }

  /// <summary>The day someone must act by (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DueDate { get; init; }

  /// <summary>The last day the document is valid (WORK-1), or <c>null</c>.</summary>
  public DateOnly? ExpiresDate { get; init; }
}