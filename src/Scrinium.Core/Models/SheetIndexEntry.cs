namespace Scrinium.Core.Models;

/// <summary>Everything the search index stores about one sheet, gathered by the indexing consumer.</summary>
/// <param name="Sheet">The sheet, with its page text loaded.</param>
/// <param name="DocumentNumber">The document number of the sheet's bundle.</param>
/// <param name="OriginalFile">
/// The original upload the sheet's page comes from: the sheet's own source file, or the file a conversion
/// was made from. Its name, content type and size are indexed.
/// </param>
/// <param name="Metadata">The original's metadata pairs, in order.</param>
/// <param name="AccessTokens">
/// The access tokens of the sheet's bundle (<see cref="Bundle.AllowedAccessTokens"/>) when the sheet was
/// read, so the index can filter sheets without a join (D8). An ACL change doesn't update them until the
/// sheet is indexed again (SEC-2).
/// </param>
/// <param name="Title">The bundle's title (POC-5), or <c>null</c>.</param>
/// <param name="DocumentTypeId">The bundle's document type (POC-5), or <c>null</c>.</param>
/// <param name="TagIds">The bundle's tags (POC-5); <c>null</c> means none.</param>
/// <param name="IsBundleAnchor">Whether the sheet is its bundle's anchor sheet (<see cref="Bundle.AnchorSheetId"/>, POC-6).</param>
/// <param name="PageCount">
/// How many sheets the bundle had when the sheet was read (UI-30), or <c>null</c> when unknown. A change to
/// a bundle's set of sheets re-indexes the whole bundle, so every sheet carries the same count.
/// </param>
public sealed record SheetIndexEntry(
  Sheet Sheet,
  long DocumentNumber,
  SourceFile OriginalFile,
  IReadOnlyList<MetadataEntry> Metadata,
  IReadOnlyList<string> AccessTokens,
  string? Title = null,
  ValueObjects.Identity? DocumentTypeId = null,
  IReadOnlyList<ValueObjects.Identity>? TagIds = null,
  bool IsBundleAnchor = false,
  int? PageCount = null);