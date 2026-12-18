using Scrinium.Client.Authentication;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// Signs in with an access token obtained outside the app (by <c>docker/ui-live-check.ps1</c>), in
/// place of the Keycloak web dialog, which can't run headless.
/// </summary>
public sealed class TokenSignInFlow : ISignInFlow
{
  /// <summary>
  /// The lifetime reported when a refresh token is given: shorter than
  /// <see cref="AuthenticationService.RenewalMargin"/>, so the first API call has to renew the token.
  /// </summary>
  public static readonly TimeSpan ShortLifetime = TimeSpan.FromSeconds(30);

  private readonly string _accessToken;
  private readonly string? _refreshToken;

  /// <param name="accessToken">The access token.</param>
  /// <param name="refreshToken">The refresh token issued with it, or <c>null</c>.</param>
  /// <exception cref="ArgumentException"><paramref name="accessToken"/> is empty.</exception>
  public TokenSignInFlow(string accessToken, string? refreshToken = null)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
    _accessToken = accessToken;
    _refreshToken = string.IsNullOrWhiteSpace(refreshToken) ? null : refreshToken;
  }

  /// <summary>
  /// Returns the token. It is also given as the ID token: Keycloak access tokens carry
  /// <c>preferred_username</c> too, and the client reads the ID token only to show the user's name.
  /// Without a refresh token the expiry is left unknown (a run takes well under the token's
  /// lifetime); with one it is <see cref="ShortLifetime"/>, so the run renews against Keycloak.
  /// </summary>
  public Task<SignInResult> SignInAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();
    TimeSpan? expiresIn = _refreshToken is null ? null : ShortLifetime;
    return Task.FromResult(new SignInResult(_accessToken, expiresIn, _accessToken, _refreshToken));
  }
}