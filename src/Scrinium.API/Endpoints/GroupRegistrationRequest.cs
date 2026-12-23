namespace Scrinium.API.Endpoints;

/// <summary>The body of <c>POST /api/principals/groups</c>: a provider group nobody has signed in with yet.</summary>
/// <param name="Provider">The configured provider's name; may be left out when only one is configured.</param>
/// <param name="GroupId">The group's id at the provider.</param>
/// <param name="DisplayName">A name to show until a member signs in; optional.</param>
public sealed record GroupRegistrationRequest(string? Provider, string? GroupId, string? DisplayName);