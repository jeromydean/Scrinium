using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Authentication;

/// <summary>A caller's roles and the union of their permissions.</summary>
/// <param name="RoleIds">The role principals.</param>
/// <param name="Permissions">Every permission any of the roles grants.</param>
public sealed record RoleSet(IReadOnlyList<Identity> RoleIds, IReadOnlySet<string> Permissions)
{
  /// <summary>No role and no permission.</summary>
  public static RoleSet Empty { get; } = new([], new HashSet<string>());
}