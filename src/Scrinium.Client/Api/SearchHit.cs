namespace Scrinium.Client.Api;

/// <summary>One bundle found by a search, shown by its best-matching sheet.</summary>
/// <param name="SheetId">The matching sheet's id.</param>
/// <param name="BundleId">The bundle's id.</param>
/// <param name="PageNumber">The sheet's 1-based page number in its bundle, or <c>null</c> when the server doesn't know it.</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when the server doesn't know it.</param>
/// <param name="FileName">The name of the file the sheet's page comes from, or <c>null</c>.</param>
/// <param name="ContentType">The content type of the original file, or <c>null</c>.</param>
/// <param name="UploadedAt">When the sheet was uploaded, or <c>null</c>.</param>
/// <param name="Snippet">The page text around the match in parts, or <c>null</c> when the page text didn't match.</param>
/// <param name="FileTitle">The file's own title from its metadata, or <c>null</c>.</param>
/// <param name="FileAuthor">The file's author from its metadata, or <c>null</c>.</param>
/// <param name="MatchingPages">
/// The bundle's matching pages in page order (capped by the request), or <c>null</c> when the server
/// listed none (a blank query matches every page).
/// </param>
/// <param name="MatchingPageCount">How many of the bundle's pages match, even above the cap, or <c>null</c> when not counted.</param>
/// <param name="Title">The title a person set on the bundle (POC-5), or <c>null</c>; shown before the file's title.</param>
/// <param name="DocumentType">The bundle's document type (POC-5), or <c>null</c>.</param>
/// <param name="Tags">The bundle's tags (POC-5); <c>null</c> or empty when it has none.</param>
/// <param name="PageCount">How many pages the bundle has (UI-30), or <c>null</c> when the server doesn't know it.</param>
/// <param name="Status">The document's status (WORK-1), or <c>null</c>.</param>
/// <param name="AssignedTo">Whom it is assigned to (WORK-1), or <c>null</c>.</param>
/// <param name="DocumentDate">What the document is dated (WORK-1), or <c>null</c>.</param>
/// <param name="DueDate">When someone must have acted (WORK-1), or <c>null</c>.</param>
/// <param name="ExpiresDate">When it stops being valid (WORK-1), or <c>null</c>.</param>
public sealed record SearchHit(
  Guid SheetId,
  Guid BundleId,
  int? PageNumber,
  long? DocumentNumber,
  string? FileName = null,
  string? ContentType = null,
  DateTimeOffset? UploadedAt = null,
  IReadOnlyList<SnippetPart>? Snippet = null,
  string? FileTitle = null,
  string? FileAuthor = null,
  IReadOnlyList<MatchingPage>? MatchingPages = null,
  long? MatchingPageCount = null,
  string? Title = null,
  HitDocumentType? DocumentType = null,
  IReadOnlyList<HitTag>? Tags = null,
  int? PageCount = null,
  HitStatus? Status = null,
  HitAssignee? AssignedTo = null,
  DateOnly? DocumentDate = null,
  DateOnly? DueDate = null,
  DateOnly? ExpiresDate = null);