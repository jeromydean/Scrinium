using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Scrinium.API.Audit;
using Scrinium.Core.Audit;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Audit;

namespace Scrinium.API.Tests;

public sealed class HttpRequestOriginTests : IDisposable
{
  private static readonly Identity Caller = Identity.FromGuid(new Guid("a11ce000-0000-4000-8000-000000000001"));
  private static readonly Principal ApiSystem = Principal.Create(
    Identity.FromGuid(new Guid("5f5f0000-0000-4000-8000-000000000001")), PrincipalKind.Service, null, SystemProcesses.Api, "Scrinium API", null, DateTimeOffset.UnixEpoch);

  private readonly Mock<ICurrentPrincipal> _principal = new();
  private readonly HttpContextAccessor _httpContext = new();
  private readonly ServiceProvider _services;
  private readonly SystemRequestOrigin _system;

  public HttpRequestOriginTests()
  {
    Mock<IPrincipalRepository> principals = new();
    principals.Setup(p => p.ResolveServiceAsync(null, SystemProcesses.Api, "Scrinium API", It.IsAny<CancellationToken>())).ReturnsAsync(ApiSystem);
    ServiceCollection services = new();
    services.AddScoped(_ => principals.Object);
    _services = services.BuildServiceProvider();
    _system = new SystemRequestOrigin(_services.GetRequiredService<IServiceScopeFactory>(), SystemProcesses.Api, "Scrinium API");
  }

  public void Dispose()
  {
    _system.Dispose();
    _services.Dispose();
  }

  [Fact]
  public async Task GetActorAsync_Person_IsTheUserWithClientAndAddress()
  {
    Resolve(PrincipalKind.User, "scrinium-desktop");
    _httpContext.HttpContext = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse("192.0.2.10") } };

    Actor actor = await Create().GetActorAsync(TestContext.Current.CancellationToken);

    Assert.Equal(new Actor(Caller, ActorKind.User, "scrinium-desktop", "192.0.2.10"), actor);
  }

  [Fact]
  public async Task GetActorAsync_Machine_IsAServiceActor()
  {
    Resolve(PrincipalKind.Service, "scrinium-import");
    _httpContext.HttpContext = new DefaultHttpContext { Connection = { RemoteIpAddress = IPAddress.Parse("2001:db8::7") } };

    Actor actor = await Create().GetActorAsync(TestContext.Current.CancellationToken);

    Assert.Equal(new Actor(Caller, ActorKind.Service, "scrinium-import", "2001:db8::7"), actor);
  }

  [Fact]
  public async Task GetActorAsync_NoConnectionAddress_HasNoAddress()
  {
    Resolve(PrincipalKind.User, null);
    _httpContext.HttpContext = new DefaultHttpContext();

    Actor actor = await Create().GetActorAsync(TestContext.Current.CancellationToken);

    Assert.Equal(((string?)null, (string?)null), (actor.ClientId, actor.IpAddress));
  }

  [Fact]
  public async Task GetActorAsync_NoResolvedCaller_IsTheApisSystemActor()
  {
    _principal.Setup(p => p.IsResolved).Returns(false);

    Actor actor = await Create().GetActorAsync(TestContext.Current.CancellationToken);

    Assert.Equal(Actor.ForSystem(ApiSystem.Id), actor);
  }

  [Fact]
  public async Task GetActorAsync_GroupPrincipal_ThrowsInvalidOperationException()
  {
    Resolve(PrincipalKind.Group, null);

    await Assert.ThrowsAsync<InvalidOperationException>(() => Create().GetActorAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Constructor_NullDependency_ThrowsArgumentNullException()
  {
    // null! tests the guards.
    Assert.Throws<ArgumentNullException>(() => new HttpRequestOrigin(null!, _principal.Object, _system));
    Assert.Throws<ArgumentNullException>(() => new HttpRequestOrigin(_httpContext, null!, _system));
    Assert.Throws<ArgumentNullException>(() => new HttpRequestOrigin(_httpContext, _principal.Object, null!));
  }

  private void Resolve(PrincipalKind kind, string? clientId)
  {
    _principal.Setup(p => p.IsResolved).Returns(true);
    _principal.Setup(p => p.PrincipalId).Returns(Caller);
    _principal.Setup(p => p.Kind).Returns(kind);
    _principal.Setup(p => p.ClientId).Returns(clientId);
  }

  private HttpRequestOrigin Create() => new(_httpContext, _principal.Object, _system);
}