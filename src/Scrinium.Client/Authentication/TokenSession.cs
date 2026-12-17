namespace Scrinium.Client.Authentication;

/// <summary>A signed-in user's access token.</summary>
/// <param name="AccessToken">The bearer token sent to the API.</param>
/// <param name="ExpiresAt">When the token stops being valid, or <c>null</c> when unknown.</param>
/// <param name="UserName">The name to show, or <c>null</c> when the ID token had none.</param>
public sealed record TokenSession(string AccessToken, DateTimeOffset? ExpiresAt, string? UserName);