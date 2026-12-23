using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Stores role mappings (POC-3 slice 2). Each change made by an admin also queues a <c>RoleMappingChanged</c> event.</summary>
public interface IRoleMappingRepository
{
  /// <summary>Returns every mapping, oldest first.</summary>
  Task<IReadOnlyList<RoleMapping>> ListAsync(CancellationToken ct = default);

  /// <summary>Returns the mapping with <paramref name="id"/>, or <c>null</c>.</summary>
  Task<RoleMapping?> FindAsync(Identity id, CancellationToken ct = default);

  /// <summary>Returns the distinct role ids mapped to any of <paramref name="principalIds"/> (groups or a service).</summary>
  Task<IReadOnlyList<Identity>> GetRoleIdsAsync(IReadOnlyCollection<Identity> principalIds, CancellationToken ct = default);

  /// <summary>
  /// Adds an admin's mapping with its <c>RoleMappingChanged</c> event in one save. Returns <c>null</c> when
  /// the role is already mapped to that principal.
  /// </summary>
  Task<RoleMapping?> AddAsync(Identity roleId, Identity principalId, Identity createdBy, CancellationToken ct = default);

  /// <summary>Deletes a mapping with its <c>RoleMappingChanged</c> event in one save.</summary>
  Task DeleteAsync(RoleMapping mapping, CancellationToken ct = default);

  /// <summary>
  /// Makes the configuration mappings exactly <paramref name="mappings"/> (role id, principal id): adds the
  /// missing ones and deletes configuration rows no longer listed. An admin's mapping of the same pair
  /// becomes a configuration one. Returns how many rows changed.
  /// </summary>
  Task<int> SyncConfigurationAsync(IReadOnlyCollection<(Identity RoleId, Identity PrincipalId)> mappings, CancellationToken ct = default);
}