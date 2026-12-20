using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Reads and writes access control entries (bundle → principal token). A sheet's access is always
/// its bundle's.
/// </summary>
public interface IAclRepository
{
  /// <summary>Returns the tokens of a bundle's entries.</summary>
  Task<IEnumerable<string>> GetTokensForResourceAsync(Identity resourceId, CancellationToken ct = default);

  /// <summary>Grants each token access to the bundle. Saves immediately.</summary>
  Task AddAsync(Identity resourceId, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>Removes every entry of the bundle. Saves immediately.</summary>
  Task RemoveAllAsync(Identity resourceId, CancellationToken ct = default);
}