namespace Scrinium.API.Endpoints;

/// <summary>One of the caller's roles in <c>GET /api/me</c> (UI-33).</summary>
/// <param name="Key">The role's key, e.g. <c>contributor</c>.</param>
/// <param name="Name">The role's name, e.g. "Contributor".</param>
/// <param name="Through">
/// The names of the caller's groups mapped to the role now, sorted. Empty for the User role, which everyone has, and
/// when the mapping was removed after the token was resolved.
/// </param>
public sealed record MeRoleResponse(string Key, string Name, IReadOnlyList<string> Through);