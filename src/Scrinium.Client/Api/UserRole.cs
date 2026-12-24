namespace Scrinium.Client.Api;

/// <summary>One of the caller's roles in <c>GET /api/me</c> (UI-33).</summary>
/// <param name="Key">The role's key, e.g. <c>contributor</c>.</param>
/// <param name="Name">The role's name, e.g. "Contributor".</param>
/// <param name="Through">The names of the caller's groups that give the role; can be empty.</param>
public sealed record UserRole(string Key, string Name, IReadOnlyList<string> Through)
{
  /// <summary>The key of the role everyone has; it grants nothing, so the client doesn't list it.</summary>
  public const string EveryoneKey = "user";
}