namespace Scrinium.Client.Authentication;

/// <summary>Talks to the identity provider's token endpoints after sign-in: renews and revokes tokens.</summary>
public interface ITokenClient
{
  /// <summary>Exchanges a refresh token for new tokens. Network and server failures are returned, not thrown.</summary>
  /// <param name="refreshToken">The current refresh token.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<TokenRefreshResult> RefreshAsync(string refreshToken, CancellationToken ct = default);

  /// <summary>Revokes a refresh token, which ends the identity provider's session. Best effort: failures are logged, not thrown.</summary>
  /// <param name="refreshToken">The refresh token to revoke.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <returns><c>true</c> when the identity provider confirmed the revocation.</returns>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<bool> RevokeAsync(string refreshToken, CancellationToken ct = default);
}