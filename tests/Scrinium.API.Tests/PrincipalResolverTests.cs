using System.Globalization;
using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Keycloak;

namespace Scrinium.API.Tests;

public sealed class PrincipalResolverTests : IDisposable
{
  private const string Issuer = "https://idp.example.test/realms/scrinium";
  private const string Subject = "c3756dd4-0000-4000-8000-0000000000c1";

  private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
  private static readonly Identity UserId = Identity.FromGuid(Guid.Parse("a11ce000-0000-4000-8000-0000000000c1"));
  private static readonly Identity ServiceId = Identity.FromGuid(Guid.Parse("5e41ce00-0000-4000-8000-0000000000c1"));
  private static readonly Identity GroupA = Identity.FromGuid(Guid.Parse("9a000000-0000-4000-8000-0000000000c1"));
  private static readonly Identity GroupB = Identity.FromGuid(Guid.Parse("9b000000-0000-4000-8000-0000000000c1"));
  private static readonly Identity RoleId = Identity.FromGuid(Guid.Parse("70e00000-0000-4000-8000-0000000000c1"));

  private static readonly string[] GroupsAB = ["a", "b"];
  private static readonly string[] GroupsB = ["b"];

  private readonly Mock<IPrincipalRepository> _principals = new();
  private readonly Mock<IKeycloakMembershipSource> _keycloak = new();
  private readonly Mock<IRoleResolver> _roles = new();
  private readonly MemoryCache _cache = new(new MemoryCacheOptions());
  private readonly FakeTimeProvider _time = new(Now);
  private readonly PrincipalResolver _resolver;

  public PrincipalResolverTests()
  {
    _principals
      .Setup(p => p.ResolveUserAsync(Issuer, Subject, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Principal.Create(UserId, PrincipalKind.User, Issuer, Subject, "user", null, Now));
    _principals
      .Setup(p => p.GetGroupIdsAsync(UserId, It.IsAny<CancellationToken>()))
      .ReturnsAsync([GroupA, GroupB]);
    _principals
      .Setup(p => p.ResolveServiceAsync(Issuer, "import", "import", It.IsAny<CancellationToken>()))
      .ReturnsAsync(Principal.Create(ServiceId, PrincipalKind.Service, Issuer, "import", "import", null, Now));
    _roles
      .Setup(r => r.ResolveAsync(It.IsAny<Identity>(), It.IsAny<PrincipalKind>(), It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new RoleSet([RoleId], new HashSet<string> { "documents.upload" }));
    _resolver = new PrincipalResolver(_principals.Object, _keycloak.Object, _roles.Object, _cache, _time);
  }

  public void Dispose() => _cache.Dispose();

  [Fact]
  public async Task ResolveAsync_User_HasItsOwnGroupAndRoleTokensAndPermissions()
  {
    ResolvedPrincipal resolved = await _resolver.ResolveAsync(UserClaims("t1", "a"), Provider(), TestContext.Current.CancellationToken);

    Assert.Equal((UserId, PrincipalKind.User), (resolved.PrincipalId, resolved.Kind));
    Assert.Equal(
      PrincipalTokens.Normalize([PrincipalTokens.ForUser(UserId), PrincipalTokens.ForGroup(GroupA), PrincipalTokens.ForGroup(GroupB), PrincipalTokens.ForRole(RoleId)]),
      resolved.Tokens);
    Assert.Equal([RoleId], resolved.RoleIds);
    Assert.Contains("documents.upload", resolved.Permissions);
  }

  [Fact]
  public async Task ResolveAsync_NewToken_ReplacesTheMembershipsWithTheTokensGroups()
  {
    await _resolver.ResolveAsync(UserClaims("t1", "a", "b"), Provider(), TestContext.Current.CancellationToken);
    await _resolver.ResolveAsync(UserClaims("t2", "b"), Provider(), TestContext.Current.CancellationToken);

    _principals.Verify(p => p.ReplaceMembershipsAsync(UserId, Issuer, MembershipSource.Claims, It.Is<IReadOnlyCollection<ExternalGroup>>(g => g.Select(x => x.ExternalId).SequenceEqual(GroupsAB)), It.IsAny<CancellationToken>()), Times.Once);
    _principals.Verify(p => p.ReplaceMembershipsAsync(UserId, Issuer, MembershipSource.Claims, It.Is<IReadOnlyCollection<ExternalGroup>>(g => g.Select(x => x.ExternalId).SequenceEqual(GroupsB)), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ResolveAsync_TokenWithoutGroups_ReplacesTheMembershipsWithNone()
  {
    await _resolver.ResolveAsync(UserClaims("t1"), Provider(), TestContext.Current.CancellationToken);

    _principals.Verify(p => p.ReplaceMembershipsAsync(UserId, Issuer, MembershipSource.Claims, It.Is<IReadOnlyCollection<ExternalGroup>>(g => g.Count == 0), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ResolveAsync_SeenToken_KeepsTheCachedResultAndDoesNotReadMembershipsAgain()
  {
    ResolvedPrincipal first = await _resolver.ResolveAsync(UserClaims("t1", "a"), Provider(), TestContext.Current.CancellationToken);

    ResolvedPrincipal second = await _resolver.ResolveAsync(UserClaims("t1", "a"), Provider(), TestContext.Current.CancellationToken);

    Assert.Same(first, second);
    _principals.Verify(p => p.ReplaceMembershipsAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<MembershipSource>(), It.IsAny<IReadOnlyCollection<ExternalGroup>>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ResolveAsync_SeenTokenThenNewToken_KeepsThenMovesTheResolvedTime()
  {
    ResolvedPrincipal first = await _resolver.ResolveAsync(UserClaims("t1", "a"), Provider(), TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromMinutes(1));

    ResolvedPrincipal again = await _resolver.ResolveAsync(UserClaims("t1", "a"), Provider(), TestContext.Current.CancellationToken);
    ResolvedPrincipal renewed = await _resolver.ResolveAsync(UserClaims("t2", "a"), Provider(), TestContext.Current.CancellationToken);

    Assert.Equal((Now, Now, Now.AddMinutes(1)), (first.ResolvedAt, again.ResolvedAt, renewed.ResolvedAt));
  }

  [Fact]
  public async Task ResolveAsync_TokenWithoutJti_IsCachedBySubjectAndIssuedAt()
  {
    List<Claim> claims = UserClaims(jti: null, "a");
    claims.Add(new Claim("iat", "1798000000"));

    await _resolver.ResolveAsync(claims, Provider(), TestContext.Current.CancellationToken);
    await _resolver.ResolveAsync(claims, Provider(), TestContext.Current.CancellationToken);

    _principals.Verify(p => p.ResolveUserAsync(Issuer, Subject, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ResolveAsync_ExpiredCacheEntry_ResolvesAgain()
  {
    List<Claim> claims = UserClaims("t1", "a");
    await _resolver.ResolveAsync(claims, Provider(), TestContext.Current.CancellationToken);

    _time.Advance(TimeSpan.FromMinutes(6));
    await _resolver.ResolveAsync(claims, Provider(), TestContext.Current.CancellationToken);

    _principals.Verify(p => p.ResolveUserAsync(Issuer, Subject, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task ResolveAsync_KeycloakSource_ReadsTheGroupsOfTheSubjectFromKeycloak()
  {
    IdentityProviderOptions provider = Provider();
    provider.MembershipSource = MembershipSource.Keycloak;
    provider.Keycloak = new KeycloakMembershipOptions { ClientId = "scrinium-membership", ClientSecret = "secret" };
    _keycloak
      .Setup(k => k.GetGroupsAsync(new KeycloakRealm(Issuer, "scrinium-membership", "secret"), Subject, It.IsAny<CancellationToken>()))
      .ReturnsAsync([new ExternalGroup("kc-group", "engineering")]);

    await _resolver.ResolveAsync(UserClaims("t1", "ignored-claim-group"), provider, TestContext.Current.CancellationToken);

    _principals.Verify(p => p.ReplaceMembershipsAsync(UserId, Issuer, MembershipSource.Keycloak, It.Is<IReadOnlyCollection<ExternalGroup>>(g => g.Single() == new ExternalGroup("kc-group", "engineering")), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ResolveAsync_KeycloakUnavailable_ThrowsAndCachesNothing()
  {
    IdentityProviderOptions provider = Provider();
    provider.MembershipSource = MembershipSource.Keycloak;
    provider.Keycloak = new KeycloakMembershipOptions { ClientId = "scrinium-membership", ClientSecret = "secret" };
    _keycloak
      .SetupSequence(k => k.GetGroupsAsync(It.IsAny<KeycloakRealm>(), Subject, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new MembershipUnavailableException("Keycloak is down."))
      .ReturnsAsync([]);
    List<Claim> claims = UserClaims("t1");

    await Assert.ThrowsAsync<MembershipUnavailableException>(() => _resolver.ResolveAsync(claims, provider, TestContext.Current.CancellationToken));
    await _resolver.ResolveAsync(claims, provider, TestContext.Current.CancellationToken);

    // The failed attempt left the memberships alone, and the retry read them afresh.
    _principals.Verify(p => p.ReplaceMembershipsAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<MembershipSource>(), It.IsAny<IReadOnlyCollection<ExternalGroup>>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ResolveAsync_ServiceClient_IsTheServicePrincipalWithoutTokens()
  {
    IdentityProviderOptions provider = Provider();
    provider.ServiceClients = ["import"];
    List<Claim> claims = [new Claim("sub", "service-account-import"), new Claim("azp", "import"), new Claim("jti", "s1")];

    ResolvedPrincipal resolved = await _resolver.ResolveAsync(claims, provider, TestContext.Current.CancellationToken);

    Assert.Equal((ServiceId, PrincipalKind.Service), (resolved.PrincipalId, resolved.Kind));
    Assert.Empty(resolved.Tokens);
    Assert.Contains("documents.upload", resolved.Permissions);
    _principals.Verify(p => p.ReplaceMembershipsAsync(It.IsAny<Identity>(), It.IsAny<string>(), It.IsAny<MembershipSource>(), It.IsAny<IReadOnlyCollection<ExternalGroup>>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void CacheKey_SameJtiFromAnotherIssuer_Differs()
  {
    IdentityProviderOptions other = Provider();
    other.Issuer = "https://other.example.test/realms/scrinium";

    Assert.NotEqual(PrincipalResolver.CacheKey(UserClaims("t1"), Provider()), PrincipalResolver.CacheKey(UserClaims("t1"), other));
  }

  [Fact]
  public void CacheKey_NoJtiAndNoIssuedAt_IsNull()
  {
    Assert.Null(PrincipalResolver.CacheKey(UserClaims(jti: null), Provider()));
  }

  private static IdentityProviderOptions Provider() => new()
  {
    Name = "keycloak",
    Issuer = Issuer,
    Audience = "scrinium-api",
    DisplayNameClaim = "preferred_username",
  };

  private static List<Claim> UserClaims(string? jti, params string[] groups)
  {
    List<Claim> claims =
    [
      new Claim("sub", Subject),
      new Claim("preferred_username", "user"),
      new Claim("exp", Now.AddMinutes(5).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)),
    ];
    if (jti is not null)
    {
      claims.Add(new Claim("jti", jti));
    }

    claims.AddRange(groups.Select(g => new Claim("groups", g)));
    return claims;
  }
}