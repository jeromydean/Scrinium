using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads and writes sheets. A bundle is a root sheet plus its children, so it has no repository of its own.</summary>
public interface ISheetRepository
{
  /// <summary>Returns a sheet with the tokens of its own ACL rows (only roots have any), or <c>null</c>.</summary>
  Task<Sheet?> GetByIdAsync(Identity id, CancellationToken ct = default);

  /// <summary>
  /// Returns the sheets with these ids, loaded as <see cref="GetByIdAsync"/> loads one (roots with their
  /// tokens, every sheet with its page text), in no particular order. Unknown ids are skipped; an id given
  /// twice returns its sheet once. The sheets are not tracked for changes.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="ids"/> is null.</exception>
  Task<IReadOnlyList<Sheet>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <summary>Returns the children of a root sheet, ordered by <see cref="Sheet.SequenceNumber"/>.</summary>
  Task<IReadOnlyList<Sheet>> GetChildrenAsync(Identity rootId, CancellationToken ct = default);

  /// <summary>Returns <c>true</c> when any sheet points at <paramref name="rootId"/>.</summary>
  Task<bool> HasChildrenAsync(Identity rootId, CancellationToken ct = default);

  /// <summary>Returns the sequence number a new last child of <paramref name="rootId"/> gets (1 when there are none).</summary>
  Task<int> GetNextSequenceNumberAsync(Identity rootId, CancellationToken ct = default);

  /// <summary>Adds a sheet. Saves immediately. Does not write ACL rows.</summary>
  Task AddAsync(Sheet sheet, CancellationToken ct = default);

  /// <summary>Saves changes to a tracked sheet. Does not write ACL rows.</summary>
  Task UpdateAsync(Sheet sheet, CancellationToken ct = default);
}