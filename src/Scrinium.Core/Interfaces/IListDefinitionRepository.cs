using Scrinium.Core.Metadata;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Stores one of the lists a Records manager keeps (POC-5). Every change is saved with its definition event, in
/// one save, through AUDIT-0's request origin.
/// </summary>
/// <typeparam name="T">The entry type.</typeparam>
public interface IListDefinitionRepository<T>
  where T : class, IListDefinition
{
  /// <summary>Returns the entries by name (case ignored); archived ones only when <paramref name="includeArchived"/>.</summary>
  Task<IReadOnlyList<T>> ListAsync(bool includeArchived, CancellationToken ct = default);

  /// <summary>Returns the entry with <paramref name="id"/>, or <c>null</c>. Not tracked.</summary>
  Task<T?> GetAsync(Identity id, CancellationToken ct = default);

  /// <summary>Returns the entries with these ids that exist. Not tracked.</summary>
  Task<IReadOnlyList<T>> GetManyAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <summary>
  /// Returns how many documents use each of <paramref name="ids"/>, whatever the caller may see; ids no document
  /// uses are left out.
  /// </summary>
  Task<IReadOnlyDictionary<Identity, int>> CountUsesAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <summary>Adds a new entry with its <see cref="ListChangeAction.Created"/> event.</summary>
  /// <returns><see cref="ListSaveStatus.Saved"/> or <see cref="ListSaveStatus.DuplicateName"/>.</returns>
  Task<ListSaveStatus> AddAsync(T entry, CancellationToken ct = default);

  /// <summary>
  /// Loads the entry, applies <paramref name="change"/> and saves it with an event for <paramref name="action"/>,
  /// unless the change left every value as it was.
  /// </summary>
  /// <returns>
  /// <see cref="ListSaveStatus.Saved"/>, <see cref="ListSaveStatus.Unchanged"/>, <see cref="ListSaveStatus.NotFound"/>
  /// or <see cref="ListSaveStatus.DuplicateName"/>, with the entry as it is now (<c>null</c> when not found).
  /// </returns>
  /// <exception cref="ArgumentException"><paramref name="change"/> threw it: an invalid value.</exception>
  Task<(ListSaveStatus Status, T? Entry)> ChangeAsync(Identity id, ListChangeAction action, Action<T> change, CancellationToken ct = default);

  /// <summary>Deletes an entry no document uses, with its <see cref="ListChangeAction.Deleted"/> event.</summary>
  /// <returns><see cref="ListSaveStatus.Saved"/>, <see cref="ListSaveStatus.NotFound"/> or <see cref="ListSaveStatus.InUse"/>.</returns>
  Task<ListSaveStatus> DeleteAsync(Identity id, CancellationToken ct = default);
}