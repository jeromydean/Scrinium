using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Keycloak;

namespace Scrinium.API.Tests;

public sealed class CurrentPrincipalMiddlewareTests : IDisposable
{
  private const string Issuer = "https://idp.example.test/realms/scrinium";
  private const string Subject = "c3756dd4-0000-4000-8000-0000000000d1";

  private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
  private static readonly Identity UserId = Identity.FromGuid(Guid.Parse("a11ce000-0000-4000-8000-0000000000d1"));

  private readonly Mock<IPrincipalRepository> _principals = new();
  private readonly Mock<IKeycloakMembershipSource> _keycloak = new();
  private readonly Mock<IRoleResolver> _roles = new();
  private readonly MemoryCache _cache = new(new MemoryCacheOptions());
  private readonly IdentityProviderOptions _provider = new()
  {
    Name = "keycloak",
    Issuer = Issuer,
    Audience = "scrinium-api",
    MembershipSource = MembershipSource.Keycloak,
    Keycloak = new KeycloakMembershipOptions { ClientId = "scrinium-membership", ClientSecret = "secret" },
  };

  private bool _nextCalled;

  public CurrentPrincipalMiddlewareTests()
  {
    _principals
      .Setup(p => p.ResolveUserAsync(Issuer, Subject, It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Principal.Create(UserId, PrincipalKind.User, Issuer, Subject, "user", null, Now));
    _principals
      .Setup(p => p.GetGroupIdsAsync(UserId, It.IsAny<CancellationToken>()))
      .ReturnsAsync([]);
    _roles
      .Setup(r => r.ResolveAsync(It.IsAny<Identity>(), It.IsAny<PrincipalKind>(), It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(RoleSet.Empty);
  }

  public void Dispose() => _cache.Dispose();

  [Fact]
  public async Task InvokeAsync_MembershipSourceFails_Returns503WithRetryAfterAndStops()
  {
    _keycloak
      .Setup(k => k.GetGroupsAsync(It.IsAny<KeycloakRealm>(), Subject, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new MembershipUnavailableException("Keycloak is down."));
    DefaultHttpContext context = SignedInContext();
    CurrentPrincipal current = new();

    await Middleware().InvokeAsync(context, current, Resolver(), Options.Create(new ScriniumAuthenticationOptions { Providers = [_provider] }));

    Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
    Assert.Equal(CurrentPrincipalMiddleware.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture), context.Response.Headers.RetryAfter.ToString());
    Assert.False(_nextCalled);
    Assert.False(current.IsResolved);
  }

  [Fact]
  public async Task InvokeAsync_SignedIn_FillsTheCurrentPrincipalAndCallsNext()
  {
    _keycloak
      .Setup(k => k.GetGroupsAsync(It.IsAny<KeycloakRealm>(), Subject, It.IsAny<CancellationToken>()))
      .ReturnsAsync([]);
    CurrentPrincipal current = new();

    await Middleware().InvokeAsync(SignedInContext(), current, Resolver(), Options.Create(new ScriniumAuthenticationOptions { Providers = [_provider] }));

    Assert.True(_nextCalled);
    Assert.Equal((UserId, "scrinium-dev"), (current.PrincipalId, current.ClientId));
  }

  [Fact]
  public async Task InvokeAsync_Anonymous_LeavesTheCurrentPrincipalUnresolvedAndCallsNext()
  {
    CurrentPrincipal current = new();
    DefaultHttpContext context = new() { RequestServices = Services() };

    await Middleware().InvokeAsync(context, current, Resolver(), Options.Create(new ScriniumAuthenticationOptions { Providers = [_provider] }));

    Assert.True(_nextCalled);
    Assert.False(current.IsResolved);
  }

  private CurrentPrincipalMiddleware Middleware() => new(
    _ =>
    {
      _nextCalled = true;
      return Task.CompletedTask;
    },
    NullLogger<CurrentPrincipalMiddleware>.Instance);

  private PrincipalResolver Resolver() => new(_principals.Object, _keycloak.Object, _roles.Object, _cache, new FakeTimeProvider(Now));

  private static DefaultHttpContext SignedInContext()
  {
    ClaimsIdentity identity = new(
      [new Claim("iss", Issuer), new Claim("sub", Subject), new Claim("jti", Guid.NewGuid().ToString()), new Claim("azp", "scrinium-dev")],
      authenticationType: "Bearer");
    return new DefaultHttpContext { User = new ClaimsPrincipal(identity), RequestServices = Services() };
  }

  private static ServiceProvider Services() => new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
}