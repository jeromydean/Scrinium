namespace Scrinium.DocumentGenerator.Samples;

/// <summary>A dev user's tokens from Keycloak: the access token and, for long runs, the refresh token that renews it.</summary>
/// <param name="AccessToken">The access token (a JWT).</param>
/// <param name="RefreshToken">The refresh token, or <c>null</c> to use the access token until it expires.</param>
public sealed record DevCredential(string AccessToken, string? RefreshToken = null);