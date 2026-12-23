using Scrinium.Core.Audit;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Tests;

/// <summary>Synthetic actors for outbox events (AUDIT-0).</summary>
public static class TestActors
{
  /// <summary>A person through the desktop, from a documentation address (RFC 5737).</summary>
  public static readonly Actor Person = new(Identity.FromGuid(new Guid("a11ce000-0000-4000-8000-000000000001")), ActorKind.User, "scrinium-desktop", "192.0.2.10");

  /// <summary>A Scrinium process's own work.</summary>
  public static readonly Actor System = Actor.ForSystem(Identity.FromGuid(new Guid("5f5f0000-0000-4000-8000-000000000009")));

  /// <summary>An origin naming <see cref="Person"/>.</summary>
  public static FixedRequestOrigin PersonOrigin => new(Person);
}