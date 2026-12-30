using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads and writes sheets.</summary>
public interface ISheetRepository
{
  /// <summary>Returns a sheet with its page text, or <c>null</c>. The sheet is tracked for changes.</summary>
  Task<Sheet?> GetByIdAsync(Identity id, CancellationToken ct = default);

  /// <summary>
  /// Returns the sheets with these ids, each with its page text, in no particular order. Unknown ids are
  /// skipped; an id given twice returns its sheet once. The sheets are not tracked for changes.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="ids"/> is null.</exception>
  Task<IReadOnlyList<Sheet>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <summary>Returns a bundle's sheets ordered by <see cref="Sheet.Position"/>, each with its page text.</summary>
  Task<IReadOnlyList<Sheet>> GetByBundleAsync(Identity bundleId, CancellationToken ct = default);

  /// <summary>
  /// Returns the id and bundle of every sheet in the given bundles, without loading the sheets (the
  /// search indexer re-indexes a bundle's sheets with these).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundleIds"/> is null.</exception>
  Task<IReadOnlyList<SheetDocumentKey>> GetKeysInBundlesAsync(IReadOnlyCollection<Identity> bundleIds, CancellationToken ct = default);

  /// <summary>
  /// Returns the id and current bundle of each of the given sheets, without loading them (the search indexer
  /// finds the bundles whose entries a sheet's change touches with these). Unknown ids are skipped.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="sheetIds"/> is null.</exception>
  Task<IReadOnlyList<SheetDocumentKey>> GetKeysAsync(IReadOnlyCollection<Identity> sheetIds, CancellationToken ct = default);

  /// <summary>
  /// Returns each sheet of a bundle, ordered by <see cref="Sheet.Position"/>, as the file it shows and
  /// where its page text came from, without loading the sheets or their texts (UI-14).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundleId"/> is null.</exception>
  Task<IReadOnlyList<SheetTextSource>> GetTextSourcesInBundleAsync(Identity bundleId, CancellationToken ct = default);

  /// <summary>Returns how many sheets a bundle has.</summary>
  Task<int> CountInBundleAsync(Identity bundleId, CancellationToken ct = default);

  /// <summary>
  /// Returns how many sheets each of the given bundles has, in one grouped query (UI-30, the index's
  /// <c>page_count</c>). A bundle with no sheets, or that doesn't exist, is left out.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundleIds"/> is null.</exception>
  Task<IReadOnlyDictionary<Identity, int>> CountInBundlesAsync(IReadOnlyCollection<Identity> bundleIds, CancellationToken ct = default);

  /// <summary>
  /// Returns each sheet's bundle and page number: its 1-based rank by <see cref="Sheet.Position"/> within
  /// the bundle it belongs to now, in one query. Unknown ids, and sheets whose bundle grants none of
  /// <paramref name="callerTokens"/>, are left out.
  /// </summary>
  /// <param name="sheetIds">The sheets.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<IReadOnlyList<SheetPageNumber>> GetPageNumbersAsync(IReadOnlyCollection<Identity> sheetIds, IReadOnlyCollection<string> callerTokens, CancellationToken ct = default);

  /// <summary>
  /// Returns the page a sheet shows, or <c>null</c> when the sheet doesn't exist or its bundle grants none
  /// of <paramref name="callerTokens"/>. One query, without the page's text or barcodes (STOR-2).
  /// </summary>
  /// <param name="sheetId">The sheet.</param>
  /// <param name="callerTokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<SheetPage?> FindVisiblePageAsync(Identity sheetId, IReadOnlyCollection<string> callerTokens, CancellationToken ct = default);

  /// <summary>
  /// Returns the ids of a bundle's sheets ordered by <see cref="Sheet.Position"/>, without loading the sheets
  /// (STOR-2); empty for an empty or unknown bundle. It doesn't check access: the caller has.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundleId"/> is null.</exception>
  Task<IReadOnlyList<Identity>> GetIdsInBundleAsync(Identity bundleId, CancellationToken ct = default);

  /// <summary>Adds a sheet. Saves immediately.</summary>
  Task AddAsync(Sheet sheet, CancellationToken ct = default);

  /// <summary>Adds sheets with one save, so a long document costs one round trip.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sheets"/> is null.</exception>
  Task AddRangeAsync(IReadOnlyCollection<Sheet> sheets, CancellationToken ct = default);

  /// <summary>Saves changes to a tracked sheet.</summary>
  Task UpdateAsync(Sheet sheet, CancellationToken ct = default);
}