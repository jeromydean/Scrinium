namespace Scrinium.Client.Api;

/// <summary>One of the caller's groups in <c>GET /api/me</c> (UI-33).</summary>
/// <param name="Id">The group's principal id.</param>
/// <param name="Name">The group's name, or its id at the provider when it has none.</param>
public sealed record UserGroup(Guid Id, string Name);