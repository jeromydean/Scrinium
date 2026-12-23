using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads, writes and locks bundles.</summary>
public interface IBundleRepository
{
  /// <summary>Returns a bundle with the tokens of its ACL rows and its tag ids, or <c>null</c>. The bundle is tracked for changes.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
  Task<Bundle?> GetByIdAsync(Identity id, CancellationToken ct = default);

  /// <summary>
  /// Returns the bundles with these ids, each with its tokens and tag ids, in no particular order. Unknown ids are
  /// skipped. The bundles are not tracked for changes.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="ids"/> is null.</exception>
  Task<IReadOnlyList<Bundle>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <summary>Adds a bundle. Saves immediately. Does not write ACL rows.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  Task AddAsync(Bundle bundle, CancellationToken ct = default);

  /// <summary>Saves changes to a tracked bundle. Does not write ACL rows.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  Task UpdateAsync(Bundle bundle, CancellationToken ct = default);

  /// <summary>Deletes a bundle that has no sheets left; its ACL rows go with it. Saves immediately.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  Task DeleteAsync(Bundle bundle, CancellationToken ct = default);

  /// <summary>
  /// Locks the bundle's row until the current transaction ends, so two writers that add or move sheets
  /// in one bundle take turns. Call it before reading the next position.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
  /// <exception cref="KeyNotFoundException">The bundle does not exist.</exception>
  Task LockAsync(Identity id, CancellationToken ct = default);

  /// <summary>Returns the position a new last sheet of the bundle gets (see <see cref="Ingestion.SheetPositions.Next"/>).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
  Task<long> GetNextPositionAsync(Identity id, CancellationToken ct = default);
}