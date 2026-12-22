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

  /// <summary>Returns how many sheets a bundle has.</summary>
  Task<int> CountInBundleAsync(Identity bundleId, CancellationToken ct = default);

  /// <summary>
  /// Returns each sheet's page number: its 1-based rank by <see cref="Sheet.Position"/> within its bundle.
  /// Unknown ids are left out.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="sheetIds"/> is null.</exception>
  Task<IReadOnlyDictionary<Identity, int>> GetPageNumbersAsync(IReadOnlyCollection<Identity> sheetIds, CancellationToken ct = default);

  /// <summary>Adds a sheet. Saves immediately.</summary>
  Task AddAsync(Sheet sheet, CancellationToken ct = default);

  /// <summary>Adds sheets with one save, so a long document costs one round trip.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sheets"/> is null.</exception>
  Task AddRangeAsync(IReadOnlyCollection<Sheet> sheets, CancellationToken ct = default);

  /// <summary>Saves changes to a tracked sheet.</summary>
  Task UpdateAsync(Sheet sheet, CancellationToken ct = default);
}