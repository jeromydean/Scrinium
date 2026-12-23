using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// Gives a role to a provider group's members or to a service principal (POC-3 slice 2). One row per role
/// and target.
/// </summary>
public sealed class RoleMapping
{
  private RoleMapping()
  {
  }

  /// <summary>The mapping's id.</summary>
  public Identity Id { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>The role principal.</summary>
  public Identity RoleId { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>The group or service principal that gets the role.</summary>
  public Identity PrincipalId { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>Where the mapping comes from.</summary>
  public RoleMappingSource Source { get; private set; }

  /// <summary>When it was made.</summary>
  public DateTimeOffset CreatedAt { get; private set; }

  /// <summary>Who made it; <c>null</c> for configuration mappings.</summary>
  public Identity? CreatedBy { get; private set; }

  /// <summary>Creates a mapping.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentException">An admin mapping has no creator, or a configuration mapping has one.</exception>
  public static RoleMapping Create(Identity id, Identity roleId, Identity principalId, RoleMappingSource source, DateTimeOffset at, Identity? createdBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(roleId);
    ArgumentNullException.ThrowIfNull(principalId);
    if (source == RoleMappingSource.Admin && createdBy is null)
    {
      throw new ArgumentException("An admin's mapping records who made it.", nameof(createdBy));
    }

    if (source == RoleMappingSource.Configuration && createdBy is not null)
    {
      throw new ArgumentException("A configuration mapping has no creator.", nameof(createdBy));
    }

    return new RoleMapping { Id = id, RoleId = roleId, PrincipalId = principalId, Source = source, CreatedAt = at, CreatedBy = createdBy };
  }
}