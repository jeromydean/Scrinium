using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Reads and writes access control entries (bundle → principal token and level). A sheet's access is always
/// its bundle's.
/// </summary>
public interface IAclRepository
{
  /// <summary>Returns a bundle's entries, oldest first.</summary>
  Task<IReadOnlyList<Acl>> GetEntriesAsync(Identity resourceId, CancellationToken ct = default);

  /// <summary>Adds the rows to the bundle: one direct row per token, one tag row per token, source and grant (the first of duplicates wins). Saves immediately.</summary>
  Task AddAsync(Identity resourceId, IEnumerable<AccessEntry> entries, DateTimeOffset at, Identity? createdBy, CancellationToken ct = default);

  /// <summary>
  /// Makes the bundle's rows match <paramref name="entries"/>, matching rows as the unique indexes do (a direct row by
  /// token, a tag row by token, source and grant): removes the rows that aren't listed, changes the level or source
  /// of the listed ones that differ, and adds the new ones. Saves immediately.
  /// </summary>
  /// <returns><c>true</c> when anything changed.</returns>
  Task<bool> ReplaceAsync(Identity resourceId, IReadOnlyList<AccessEntry> entries, DateTimeOffset at, Identity? changedBy, CancellationToken ct = default);

  /// <summary>Returns <c>true</c> when any of the tokens holds Manage on any bundle.</summary>
  Task<bool> HoldsManageAnywhereAsync(IReadOnlyCollection<string> tokens, CancellationToken ct = default);
}