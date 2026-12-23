namespace Scrinium.API.Endpoints;

/// <summary>The JSON of <c>GET /api/me</c>.</summary>
/// <param name="PrincipalId">The caller's principal id.</param>
/// <param name="DisplayName">The caller's name as the identity provider gave it.</param>
/// <param name="Permissions">The permissions of the caller's roles (see <c>Permissions</c>), sorted.</param>
public sealed record MeResponse(Guid PrincipalId, string DisplayName, IReadOnlyList<string> Permissions);