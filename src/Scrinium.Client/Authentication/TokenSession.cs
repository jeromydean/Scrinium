namespace Scrinium.Client.Authentication;

/// <summary>A signed-in user's tokens.</summary>
/// <param name="AccessToken">The bearer token sent to the API.</param>
/// <param name="ExpiresAt">When the access token stops being valid, or <c>null</c> when unknown.</param>
/// <param name="UserName">The name to show, or <c>null</c> when the ID token had none.</param>
/// <param name="RefreshToken">The token that renews <paramref name="AccessToken"/>, or <c>null</c> when there is none.</param>
/// <param name="RefreshExpiresAt">When <paramref name="RefreshToken"/> stops working, so the session ends if unused (UI-29); <c>null</c> when unknown.</param>
public sealed record TokenSession(string AccessToken, DateTimeOffset? ExpiresAt, string? UserName, string? RefreshToken = null, DateTimeOffset? RefreshExpiresAt = null);