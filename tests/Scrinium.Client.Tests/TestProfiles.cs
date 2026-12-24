using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

/// <summary>Obviously synthetic answers of <c>GET /api/me</c> (UI-33).</summary>
public static class TestProfiles
{
  /// <summary>When the test profiles' access was checked.</summary>
  public static readonly DateTimeOffset CheckedAt = new(2026, 12, 24, 14, 32, 5, TimeSpan.Zero);

  /// <summary>A caller with these permissions, no groups and only the User role.</summary>
  public static UserProfile With(string name, params string[] permissions) =>
    new(Guid.NewGuid(), name, permissions, null, null, [], [new UserRole(UserRole.EveryoneKey, "User", [])], CheckedAt);

  /// <summary>Jane, a contributor through scrinium-users who is also in engineering.</summary>
  public static UserProfile Jane() => new(
    Guid.Parse("a11ce000-0000-4000-8000-000000000033"),
    "Jane Doe",
    ["documents.upload"],
    "jane@example.com",
    "keycloak",
    [new UserGroup(Guid.NewGuid(), "engineering"), new UserGroup(Guid.NewGuid(), "scrinium-users")],
    [new UserRole(UserRole.EveryoneKey, "User", []), new UserRole("contributor", "Contributor", ["scrinium-users"])],
    CheckedAt);
}