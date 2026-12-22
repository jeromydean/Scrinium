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
  string? FileAuthor);