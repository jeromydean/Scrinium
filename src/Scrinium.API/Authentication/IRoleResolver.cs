using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Authentication;

/// <summary>Works out a caller's Scrinium roles and their permissions from their groups or service principal (SEC-1).</summary>
public interface IRoleResolver
{
  /// <summary>Returns the roles of a user in <paramref name="groupIds"/>, or of a service, and the union of their permissions.</summary>
  Task<RoleSet> ResolveAsync(Identity principalId, PrincipalKind kind, IReadOnlyCollection<Identity> groupIds, CancellationToken ct = default);
}