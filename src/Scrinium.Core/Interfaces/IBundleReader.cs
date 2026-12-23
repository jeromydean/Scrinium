using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Reads bundles and sheet renditions for a caller. A sheet's access is its bundle's ACL; a caller who
/// may not see a bundle is told it does not exist.
/// </summary>
public interface IBundleReader
{
  /// <summary>Returns a bundle's sheets ordered by position.</summary>
  /// <param name="bundleId">The bundle id.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<BundleSheetsResult> GetSheetsAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct = default);

  /// <summary>
  /// Returns what the inspector shows about a bundle (UI-14): its facts, original files, text sources
  /// and its ACL counted by kind. <c>null</c> when the bundle doesn't exist or grants none of the caller's tokens.
  /// </summary>
  /// <param name="bundleId">The bundle id.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<BundleDetails?> GetDetailsAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct = default);

  /// <summary>
  /// Returns the metadata pairs of a bundle's original files, one entry per original in the order of
  /// its first page (a conversion's pairs are stored on its original). <c>null</c> when the bundle
  /// doesn't exist or grants none of the caller's tokens.
  /// </summary>
  /// <param name="bundleId">The bundle id.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<IReadOnlyList<BundleFileMetadata>?> GetMetadataAsync(Identity bundleId, IReadOnlyList<string> callerTokens, CancellationToken ct = default);

  /// <summary>
  /// Returns a sheet's page text and its source (UI-14). <c>null</c> when the sheet doesn't exist or
  /// its bundle grants none of the caller's tokens.
  /// </summary>
  /// <param name="sheetId">The sheet.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<SheetText?> GetSheetTextAsync(Identity sheetId, IReadOnlyList<string> callerTokens, CancellationToken ct = default);

  /// <summary>Opens one rendition of a sheet's page. Access is checked before storage is touched.</summary>
  /// <param name="sheetId">The sheet.</param>
  /// <param name="kind">The rendition to open.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<RenditionResult> OpenRenditionAsync(Identity sheetId, RenditionKind kind, IReadOnlyList<string> callerTokens, CancellationToken ct = default);

  /// <summary>
  /// Returns the page numbers of sheets a search found, keyed by sheet id. Page numbers are ranks by
  /// position within the bundle the sheet belongs to now, read in one query. A sheet is left out when it
  /// no longer exists, has left the bundle it was found in (it moved since it was indexed), or its bundle
  /// grants none of the caller's tokens.
  /// </summary>
  /// <param name="sheets">Each sheet with the bundle the search found it in.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<IReadOnlyDictionary<Identity, int>> GetPageNumbersAsync(IReadOnlyCollection<SheetDocumentKey> sheets, IReadOnlyList<string> callerTokens, CancellationToken ct = default);
}