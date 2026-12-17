namespace Scrinium.Client;

/// <summary>The settings read from the command line.</summary>
/// <param name="ApiBaseUrl">The API's base address, ending with <c>/</c>.</param>
/// <param name="Authority">The OpenID Connect issuer, e.g. the Keycloak realm URL.</param>
public sealed record ClientSettings(Uri ApiBaseUrl, Uri Authority);