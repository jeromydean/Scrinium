using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads and writes principals and memberships (SEC-3).</summary>
public interface IPrincipalRepository
{
  /// <summary>
  /// Returns the user for (<paramref name="issuer"/>, <paramref name="subject"/>), creating it on a first
  /// visit; updates its display name, email and last-seen time. Saves immediately.
  /// </summary>
  Task<Principal> ResolveUserAsync(string issuer, string subject, string? displayName, string? email, CancellationToken ct = default);

  /// <summary>
  /// Returns the service for (<paramref name="issuer"/>, <paramref name="clientId"/>), creating it on a first
  /// visit. <paramref name="issuer"/> is <c>null</c> for Scrinium's own processes. Saves immediately.
  /// </summary>
  Task<Principal> ResolveServiceAsync(string? issuer, string clientId, string? displayName, CancellationToken ct = default);

  /// <summary>
  /// Returns the group for (<paramref name="issuer"/>, <paramref name="groupId"/>), creating it when nobody
  /// reported it before. A non-blank <paramref name="displayName"/> replaces the stored one. Saves immediately.
  /// </summary>
  Task<Principal> ResolveGroupAsync(string issuer, string groupId, string? displayName, CancellationToken ct = default);

  /// <summary>Returns the role with <paramref name="key"/>, creating it when missing. Saves immediately.</summary>
  Task<Principal> ResolveRoleAsync(string key, string displayName, CancellationToken ct = default);

  /// <summary>Returns the principals with these ids (missing ids are left out).</summary>
  Task<IReadOnlyList<Principal>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <summary>
  /// Replaces the user's memberships with <paramref name="groups"/> (issuer <paramref name="issuer"/>),
  /// resolving or creating each group principal, in one transaction. Returns the group principals.
  /// </summary>
  Task<IReadOnlyList<Principal>> ReplaceMembershipsAsync(Identity userId, string issuer, MembershipSource source, IReadOnlyCollection<ExternalGroup> groups, CancellationToken ct = default);

  /// <summary>Returns the ids of the groups the user belongs to.</summary>
  Task<IReadOnlyList<Identity>> GetGroupIdsAsync(Identity userId, CancellationToken ct = default);

  /// <summary>Returns the ids of the groups each of <paramref name="userIds"/> belongs to; users without groups are left out (WORK-1).</summary>
  Task<IReadOnlyDictionary<Identity, IReadOnlyList<Identity>>> GetGroupIdsForAsync(IReadOnlyCollection<Identity> userIds, CancellationToken ct = default);

  /// <summary>
  /// Finds principals of <paramref name="kinds"/> whose display name, email or external id contains
  /// <paramref name="query"/> (case ignored; blank matches all), by display name, at most <paramref name="limit"/>.
  /// </summary>
  Task<IReadOnlyList<Principal>> SearchAsync(string? query, IReadOnlyCollection<PrincipalKind> kinds, int limit, CancellationToken ct = default);
}