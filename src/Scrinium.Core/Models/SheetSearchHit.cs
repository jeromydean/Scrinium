using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A bundle that matched a search, represented by its best-matching sheet.</summary>
/// <param name="SheetId">The representing sheet: the best match, the lowest page on a tie.</param>
/// <param name="RootId">The root sheet (bundle) the sheet belongs to; equals <paramref name="SheetId"/> for a root.</param>
/// <param name="SequenceNumber">The sheet's position in its bundle.</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when it is not indexed.</param>
/// <param name="FileName">The name of the file the sheet's page comes from, or <c>null</c>.</param>
/// <param name="ContentType">The content type of the original file, or <c>null</c>.</param>
/// <param name="UploadedAt">When the sheet was uploaded, or <c>null</c>.</param>
/// <param name="Snippet">The highlighted page text around the match, or <c>null</c> when the page text didn't match.</param>
public sealed record SheetSearchHit(
  Identity SheetId,
  Identity RootId,
  int SequenceNumber,
  long? DocumentNumber,
  string? FileName = null,
  string? ContentType = null,
  DateTimeOffset? UploadedAt = null,
  IReadOnlyList<SearchSnippetPart>? Snippet = null);