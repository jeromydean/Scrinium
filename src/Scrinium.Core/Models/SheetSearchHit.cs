using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>A bundle that matched a search, represented by its best-matching sheet.</summary>
/// <param name="SheetId">
/// The representing sheet: the best match, the lowest position on a tie; the bundle's first sheet when no page has a word (it
/// was found by its title, its file or a filter).
/// </param>
/// <param name="BundleId">The bundle the sheet belongs to.</param>
/// <param name="Position">The sheet's position in its bundle (sparse; see <see cref="Sheet.Position"/>).</param>
/// <param name="DocumentNumber">The bundle's document number, or <c>null</c> when it is not indexed.</param>
/// <param name="FileName">The name of the file the sheet's page comes from, or <c>null</c>.</param>
/// <param name="ContentType">The content type of the original file, or <c>null</c>.</param>
/// <param name="UploadedAt">When the sheet was uploaded, or <c>null</c>.</param>
/// <param name="Snippet">The highlighted page text around the match, or <c>null</c> when the page text didn't match.</param>
/// <param name="FileTitle">The file's own title from its metadata (<c>dc:title</c>), or <c>null</c>.</param>
/// <param name="FileAuthor">The file's author from its metadata, or <c>null</c>.</param>
/// <param name="MatchingSheets">
/// The bundle's sheets with any of the words (all of them for <see cref="SheetSearchRequest.WithinOnePage"/>) in position
/// order, at most <see cref="SheetSearchRequest.MatchingPages"/>; <c>null</c> when none were asked for, none has a word or
/// there are no words to find (every sheet matches).
/// </param>
/// <param name="MatchingSheetCount">
/// How many of the bundle's sheets match, even above the cap; <c>null</c> when matching sheets weren't asked for.
/// </param>
/// <param name="Title">The bundle's title (POC-5), or <c>null</c>.</param>
/// <param name="DocumentTypeId">The bundle's document type (POC-5), or <c>null</c>.</param>
/// <param name="TagIds">The bundle's tags (POC-5); <c>null</c> means none.</param>
/// <param name="PageCount">How many sheets the bundle has (UI-30), or <c>null</c> when it is not indexed.</param>
public sealed record SheetSearchHit(
  Identity SheetId,
  Identity BundleId,
  long Position,
  long? DocumentNumber,
  string? FileName = null,
  string? ContentType = null,
  DateTimeOffset? UploadedAt = null,
  IReadOnlyList<SearchSnippetPart>? Snippet = null,
  string? FileTitle = null,
  string? FileAuthor = null,
  IReadOnlyList<MatchingSheet>? MatchingSheets = null,
  long? MatchingSheetCount = null,
  string? Title = null,
  Identity? DocumentTypeId = null,
  IReadOnlyList<Identity>? TagIds = null,
  int? PageCount = null)
{
  /// <summary>The bundle's status (WORK-1), or <c>null</c>.</summary>
  public Identity? StatusId { get; init; }

  /// <summary>The user or group the bundle is assigned to (WORK-1), or <c>null</c>.</summary>
  public Identity? AssignedToId { get; init; }

  /// <summary>The bundle's document date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DocumentDate { get; init; }

  /// <summary>The bundle's due date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DueDate { get; init; }

  /// <summary>The bundle's expiry date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? ExpiresDate { get; init; }
}