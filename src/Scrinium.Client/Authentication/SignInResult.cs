namespace Scrinium.Client.Authentication;

/// <summary>The tokens a successful sign-in returned.</summary>
/// <param name="AccessToken">The bearer token sent to the API.</param>
/// <param name="ExpiresIn">How long the access token is valid, or <c>null</c> when the server didn't say.</param>
/// <param name="IdToken">The OpenID Connect ID token, or <c>null</c>. Used only for the display name.</param>
public sealed record SignInResult(string AccessToken, TimeSpan? ExpiresIn, string? IdToken);