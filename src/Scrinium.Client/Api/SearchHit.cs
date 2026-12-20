namespace Scrinium.Client.Api;

/// <summary>One bundle found by a search, shown by its best-matching sheet.</summary>
/// <param name="SheetId">The matching sheet's id.</param>
/// <param name="RootId">The id of the bundle's root sheet.</param>
/// <param name="SequenceNumber">The sheet's position in its bundle (0 for the root).</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when the server doesn't know it.</param>
/// <param name="FileName">The name of the file the sheet's page comes from, or <c>null</c>.</param>
/// <param name="ContentType">The content type of the original file, or <c>null</c>.</param>
/// <param name="UploadedAt">When the sheet was uploaded, or <c>null</c>.</param>
/// <param name="Snippet">The page text around the match in parts, or <c>null</c> when the page text didn't match.</param>
public sealed record SearchHit(
  Guid SheetId,
  Guid RootId,
  int SequenceNumber,
  long? DocumentNumber,
  string? FileName = null,
  string? ContentType = null,
  DateTimeOffset? UploadedAt = null,
  IReadOnlyList<SnippetPart>? Snippet = null);