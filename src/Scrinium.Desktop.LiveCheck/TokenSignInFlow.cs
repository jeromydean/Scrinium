using Scrinium.Client.Authentication;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// Signs in with an access token obtained outside the app (by <c>docker/ui-live-check.ps1</c>), in
/// place of the Keycloak web dialog, which can't run headless.
/// </summary>
public sealed class TokenSignInFlow : ISignInFlow
{
  private readonly string _accessToken;

  /// <exception cref="ArgumentException"><paramref name="accessToken"/> is empty.</exception>
  public TokenSignInFlow(string accessToken)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
    _accessToken = accessToken;
  }

  /// <summary>
  /// Returns the token. It is also given as the ID token: Keycloak access tokens carry
  /// <c>preferred_username</c> too, and the client reads the ID token only to show the user's name.
  /// The expiry is left unknown; a run takes well under the token's lifetime.
  /// </summary>
  public Task<SignInResult> SignInAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();
    return Task.FromResult(new SignInResult(_accessToken, null, _accessToken));
  }
}