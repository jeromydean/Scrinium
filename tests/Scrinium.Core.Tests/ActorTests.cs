using Scrinium.Core.Audit;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class ActorTests
{
  private static readonly Identity Principal = Identity.FromGuid(new Guid("a11ce000-0000-4000-8000-000000000001"));

  [Fact]
  public void Constructor_PersonWithClientAndAddress_KeepsThemTrimmed()
  {
    Actor actor = new(Principal, ActorKind.User, " scrinium-desktop ", " 2001:db8::1 ");

    Assert.Equal((Principal, ActorKind.User, "scrinium-desktop", "2001:db8::1"), (actor.PrincipalId, actor.Kind, actor.ClientId, actor.IpAddress));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("  ")]
  public void Constructor_BlankClientAndAddress_AreNull(string? value)
  {
    Actor actor = new(Principal, ActorKind.Service, value, value);

    Assert.Equal(((string?)null, (string?)null), (actor.ClientId, actor.IpAddress));
  }

  [Fact]
  public void Constructor_LongClientId_IsCut()
  {
    Actor actor = new(Principal, ActorKind.Service, new string('c', Actor.MaxClientIdLength + 10), null);

    Assert.Equal(Actor.MaxClientIdLength, actor.ClientId?.Length);
  }

  [Fact]
  public void Constructor_LongAddress_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new Actor(Principal, ActorKind.User, null, new string('1', Actor.MaxIpAddressLength + 1)));
  }

  [Theory]
  [InlineData("scrinium-desktop", null)]
  [InlineData(null, "192.0.2.10")]
  public void Constructor_SystemWithClientOrAddress_ThrowsArgumentException(string? clientId, string? ipAddress)
  {
    Assert.Throws<ArgumentException>(() => new Actor(Principal, ActorKind.System, clientId, ipAddress));
  }

  [Fact]
  public void Constructor_UnknownKind_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new Actor(Principal, (ActorKind)0, null, null));
  }

  [Fact]
  public void Constructor_NullPrincipal_ThrowsArgumentNullException()
  {
    // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new Actor(null!, ActorKind.User, null, null));
  }

  [Fact]
  public void ForSystem_Principal_IsSystemWithoutClientOrAddress()
  {
    Actor actor = Actor.ForSystem(Principal);

    Assert.Equal((Principal, ActorKind.System, (string?)null, (string?)null), (actor.PrincipalId, actor.Kind, actor.ClientId, actor.IpAddress));
  }

  [Fact]
  public async Task FixedRequestOrigin_Always_GivesItsActor()
  {
    FixedRequestOrigin origin = new(Actor.ForSystem(Principal));

    Assert.Same(origin.Actor, await origin.GetActorAsync(TestContext.Current.CancellationToken));
  }
}