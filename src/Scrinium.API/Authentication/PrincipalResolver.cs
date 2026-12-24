using System.Globalization;
using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Keycloak;

namespace Scrinium.API.Authentication;

/// <summary>
/// Turns a validated access token into an internal principal (SEC-3). On a token not seen before it resolves
/// the user or service, replaces the user's memberships from the provider's membership source, and works out
/// roles and tokens from the memberships table; the result is reused for the rest of the token's lifetime.
/// A failing membership source throws <see cref="MembershipUnavailableException"/>: nothing is decided on stale groups.
/// </summary>
public sealed class PrincipalResolver
{
  /// <summary>How long a result is kept when a token has no usable <c>exp</c> (validation requires one).</summary>
  public static readonly TimeSpan FallbackLifetime = TimeSpan.FromMinutes(5);

  private readonly IPrincipalRepository _principals;
  private readonly IKeycloakMembershipSource _keycloak;
  private readonly IRoleResolver _roles;
  private readonly IMemoryCache _cache;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the resolver.</summary>
  public PrincipalResolver(IPrincipalRepository principals, IKeycloakMembershipSource keycloak, IRoleResolver roles, IMemoryCache cache, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(principals);
    ArgumentNullException.ThrowIfNull(keycloak);
    ArgumentNullException.ThrowIfNull(roles);
    ArgumentNullException.ThrowIfNull(cache);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _principals = principals;
    _keycloak = keycloak;
    _roles = roles;
    _cache = cache;
    _timeProvider = timeProvider;
  }

  /// <summary>
  /// The cache key of a token: issuer and <c>jti</c>, or issuer, subject and <c>iat</c> when there is no <c>jti</c>.
  /// <c>null</c> when neither is there, so the token is resolved on every request.
  /// </summary>
  public static string? CacheKey(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider)
  {
    ArgumentNullException.ThrowIfNull(claims);
    ArgumentNullException.ThrowIfNull(provider);

    string? jti = TokenRules.First(claims, "jti");
    if (jti is not null)
    {
      return string.Join('\n', "principal", provider.Issuer, "jti", jti);
    }

    string? subject = TokenRules.First(claims, "sub");
    string? issuedAt = TokenRules.First(claims, "iat");
    return subject is null || issuedAt is null ? null : string.Join('\n', "principal", provider.Issuer, "sub", subject, issuedAt);
  }

  /// <summary>Returns the principal of a validated token from <paramref name="provider"/>.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="InvalidOperationException">The token has no subject (validation refuses those first).</exception>
  /// <exception cref="MembershipUnavailableException">The membership source failed.</exception>
  public async Task<ResolvedPrincipal> ResolveAsync(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(claims);
    ArgumentNullException.ThrowIfNull(provider);

    string? key = CacheKey(claims, provider);
    // The entry carries its own expiry, checked against the injected clock (the cache keeps its own).
    if (key is not null && _cache.TryGetValue(key, out CachedPrincipal? cached) && cached is not null && _timeProvider.GetUtcNow() < cached.ExpiresAt)
    {
      return cached.Principal;
    }

    ResolvedPrincipal resolved = TokenRules.IsService(claims, provider)
      ? await ResolveServiceAsync(claims, provider, ct)
      : await ResolveUserAsync(claims, provider, ct);

    TimeSpan lifetime = Lifetime(claims);
    if (key is not null && lifetime > TimeSpan.Zero)
    {
      _cache.Set(key, new CachedPrincipal(resolved, _timeProvider.GetUtcNow() + lifetime), lifetime);
    }

    return resolved;
  }

  private async Task<ResolvedPrincipal> ResolveServiceAsync(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider, CancellationToken ct)
  {
    // IsService checked azp is set.
    string clientId = TokenRules.FindClientId(claims) ?? throw new InvalidOperationException("A service token has no client id.");
    Principal service = await _principals.ResolveServiceAsync(provider.Issuer, clientId, clientId, ct);
    RoleSet roles = await _roles.ResolveAsync(service.Id, PrincipalKind.Service, [], ct);

    // A service never appears on an ACL, so it holds no tokens: what it may do comes from permissions only.
    return new ResolvedPrincipal(service.Id, PrincipalKind.Service, [], roles.RoleIds, roles.Permissions, _timeProvider.GetUtcNow());
  }

  private async Task<ResolvedPrincipal> ResolveUserAsync(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider, CancellationToken ct)
  {
    string subject = TokenRules.FindSubject(claims, provider) ?? throw new InvalidOperationException("The token has no subject.");
    Principal user = await _principals.ResolveUserAsync(
      provider.Issuer,
      subject,
      TokenRules.First(claims, provider.DisplayNameClaim),
      TokenRules.First(claims, provider.EmailClaim),
      ct);

    // A new token replaces the memberships from its source, never adds to them.
    IReadOnlyList<ExternalGroup> groups = await ReadGroupsAsync(claims, provider, subject, ct);
    await _principals.ReplaceMembershipsAsync(user.Id, provider.Issuer, provider.MembershipSource, groups, ct);

    // Authorization reads only the memberships table.
    IReadOnlyList<Identity> groupIds = await _principals.GetGroupIdsAsync(user.Id, ct);
    RoleSet roles = await _roles.ResolveAsync(user.Id, PrincipalKind.User, groupIds, ct);

    List<string> tokens = [PrincipalTokens.ForUser(user.Id)];
    tokens.AddRange(groupIds.Select(PrincipalTokens.ForGroup));
    tokens.AddRange(roles.RoleIds.Select(PrincipalTokens.ForRole));
    return new ResolvedPrincipal(user.Id, PrincipalKind.User, PrincipalTokens.Normalize(tokens), roles.RoleIds, roles.Permissions, _timeProvider.GetUtcNow());
  }

  private async Task<IReadOnlyList<ExternalGroup>> ReadGroupsAsync(IReadOnlyCollection<Claim> claims, IdentityProviderOptions provider, string subject, CancellationToken ct)
  {
    switch (provider.MembershipSource)
    {
      case MembershipSource.Claims:
        return TokenRules.FindGroupIds(claims, provider).Select(id => new ExternalGroup(id, null)).ToList();
      case MembershipSource.Keycloak:
        // Startup validation requires these settings for the Keycloak source.
        KeycloakMembershipOptions settings = provider.Keycloak ?? throw new InvalidOperationException($"Provider {provider.Name} has no Keycloak settings.");

        // Keycloak's sub is the user's id in its admin API.
        return await _keycloak.GetGroupsAsync(new KeycloakRealm(provider.Issuer, settings.ClientId, settings.ClientSecret), subject, ct);
      default:
        throw new InvalidOperationException($"Membership source {provider.MembershipSource} can't be read from a token.");
    }
  }

  private TimeSpan Lifetime(IReadOnlyCollection<Claim> claims)
  {
    string? exp = TokenRules.First(claims, "exp");
    if (exp is null || !long.TryParse(exp, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds))
    {
      return FallbackLifetime;
    }

    return DateTimeOffset.FromUnixTimeSeconds(seconds) - _timeProvider.GetUtcNow();
  }

  private sealed record CachedPrincipal(ResolvedPrincipal Principal, DateTimeOffset ExpiresAt);
}