using Scrinium.Client.Authentication;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>The tokens a live check run started with, and the store that holds the current ones.</summary>
/// <param name="InitialAccessToken">The access token from <c>docker/get-dev-token.ps1</c>.</param>
/// <param name="HasRefreshToken"><c>true</c> when a refresh token was given, so the client renews against Keycloak.</param>
/// <param name="Store">The client's token store.</param>
public sealed record LiveTokens(string InitialAccessToken, bool HasRefreshToken, ITokenStore Store);