using Microsoft.Extensions.DependencyInjection;
using Moq;
using Scrinium.Core.Audit;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Audit;

namespace Scrinium.Infrastructure.Tests;

public sealed class SystemRequestOriginTests
{
  private static readonly Principal Worker = Principal.Create(
    Identity.FromGuid(new Guid("5f5f0000-0000-4000-8000-000000000009")), PrincipalKind.Service, null, SystemProcesses.Worker, "Scrinium Worker", null, DateTimeOffset.UnixEpoch);

  private readonly Mock<IPrincipalRepository> _principals = new();

  [Fact]
  public async Task GetActorAsync_FirstCall_ResolvesTheProcessesServicePrincipalAsSystem()
  {
    _principals.Setup(p => p.ResolveServiceAsync(null, SystemProcesses.Worker, "Scrinium Worker", It.IsAny<CancellationToken>())).ReturnsAsync(Worker);
    using ServiceProvider provider = Provider();
    using SystemRequestOrigin origin = Create(provider);

    Actor actor = await origin.GetActorAsync(TestContext.Current.CancellationToken);

    Assert.Equal(Actor.ForSystem(Worker.Id), actor);
  }

  [Fact]
  public async Task GetActorAsync_SecondCall_KeepsTheFirstAnswer()
  {
    _principals.Setup(p => p.ResolveServiceAsync(null, SystemProcesses.Worker, "Scrinium Worker", It.IsAny<CancellationToken>())).ReturnsAsync(Worker);
    using ServiceProvider provider = Provider();
    using SystemRequestOrigin origin = Create(provider);

    Actor first = await origin.GetActorAsync(TestContext.Current.CancellationToken);
    Actor second = await origin.GetActorAsync(TestContext.Current.CancellationToken);

    Assert.Same(first, second);
    _principals.Verify(p => p.ResolveServiceAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task GetActorAsync_LookupFailed_TriesAgainNextTime()
  {
    _principals.SetupSequence(p => p.ResolveServiceAsync(null, SystemProcesses.Worker, "Scrinium Worker", It.IsAny<CancellationToken>()))
      .ThrowsAsync(new InvalidOperationException("database down"))
      .ReturnsAsync(Worker);
    using ServiceProvider provider = Provider();
    using SystemRequestOrigin origin = Create(provider);

    await Assert.ThrowsAsync<InvalidOperationException>(() => origin.GetActorAsync(TestContext.Current.CancellationToken));
    Actor actor = await origin.GetActorAsync(TestContext.Current.CancellationToken);

    Assert.Equal(Worker.Id, actor.PrincipalId);
  }

  [Fact]
  public void Constructor_BadArguments_Throw()
  {
    using ServiceProvider provider = Provider();
    IServiceScopeFactory scopes = provider.GetRequiredService<IServiceScopeFactory>();

    // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new SystemRequestOrigin(null!, SystemProcesses.Worker, "Worker"));
    Assert.Throws<ArgumentException>(() => new SystemRequestOrigin(scopes, " ", "Worker"));
    Assert.Throws<ArgumentException>(() => new SystemRequestOrigin(scopes, SystemProcesses.Worker, ""));
  }

  [Fact]
  public void AddSystemRequestOrigin_Registered_IsTheProcessesOrigin()
  {
    ServiceCollection services = new();
    services.AddSystemRequestOrigin(SystemProcesses.Processing, "Scrinium processing worker");
    using ServiceProvider provider = services.BuildServiceProvider();

    Assert.Same(provider.GetRequiredService<SystemRequestOrigin>(), provider.GetRequiredService<IRequestOrigin>());
  }

  private ServiceProvider Provider()
  {
    ServiceCollection services = new();
    services.AddScoped(_ => _principals.Object);
    return services.BuildServiceProvider();
  }

  private static SystemRequestOrigin Create(ServiceProvider provider) =>
    new(provider.GetRequiredService<IServiceScopeFactory>(), SystemProcesses.Worker, "Scrinium Worker");
}