namespace Scrinium.API.Endpoints;

/// <summary>One search hit (one bundle, shown by its best-matching sheet) as the API returns it, with plain GUID ids.</summary>
/// <param name="SheetId">The matching sheet that represents the bundle.</param>
/// <param name="RootId">The root sheet (bundle) the sheet belongs to; equals <paramref name="SheetId"/> for a root.</param>
/// <param name="SequenceNumber">The sheet's position in its bundle (0 for a root).</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when it is unknown.</param>
/// <param name="FileName">The name of the file the sheet's page comes from, or <c>null</c>.</param>
/// <param name="ContentType">The content type of the original file, or <c>null</c>.</param>
/// <param name="UploadedAt">When the sheet was uploaded, or <c>null</c>.</param>
/// <param name="Snippet">The page text around the match in parts, or <c>null</c> when the page text didn't match.</param>
public sealed record SearchHitResponse(
  Guid SheetId,
  Guid RootId,
  int SequenceNumber,
  long? DocumentNumber,
  string? FileName,
  string? ContentType,
  DateTimeOffset? UploadedAt,
  IReadOnlyList<SnippetPartResponse>? Snippet);