using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Authentication;

/// <summary>What one access token resolved to; cached for the token's lifetime and never changed.</summary>
/// <param name="PrincipalId">The user or service principal.</param>
/// <param name="Kind">User or service.</param>
/// <param name="Tokens">The caller's internal tokens (own, groups', roles'); empty for a service.</param>
/// <param name="RoleIds">The caller's roles.</param>
/// <param name="Permissions">The union of the roles' permissions.</param>
public sealed record ResolvedPrincipal(
  Identity PrincipalId,
  PrincipalKind Kind,
  IReadOnlyList<string> Tokens,
  IReadOnlyList<Identity> RoleIds,
  IReadOnlySet<string> Permissions);