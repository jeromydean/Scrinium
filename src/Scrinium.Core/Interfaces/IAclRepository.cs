using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Reads and writes access control entries (resource → principal token). Only root sheets have
/// entries; a child sheet's access is always its root's.
/// </summary>
public interface IAclRepository
{
  Task<IEnumerable<string>> GetTokensForResourceAsync(Identity resourceId, CancellationToken ct = default);

  /// <summary>Grants each token access to the resource. Saves immediately.</summary>
  Task AddAsync(Identity resourceId, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>Removes every entry of the resource. Saves immediately.</summary>
  Task RemoveAllAsync(Identity resourceId, CancellationToken ct = default);
}