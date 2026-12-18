namespace Scrinium.Client.Authentication;

/// <summary>The result of <see cref="ITokenClient.RefreshAsync"/>.</summary>
/// <param name="Outcome">How the attempt ended.</param>
/// <param name="Tokens">The new tokens when <paramref name="Outcome"/> is <see cref="TokenRefreshOutcome.Renewed"/>, otherwise <c>null</c>.</param>
/// <param name="Reason">Why it failed (an OAuth error code or a short description, never a token), or <c>null</c> when renewed.</param>
public sealed record TokenRefreshResult(TokenRefreshOutcome Outcome, SignInResult? Tokens, string? Reason)
{
  /// <summary>New tokens were issued.</summary>
  public static TokenRefreshResult Renewed(SignInResult tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    return new(TokenRefreshOutcome.Renewed, tokens, null);
  }

  /// <summary>The identity provider refused the refresh token with <paramref name="error"/> (e.g. <c>invalid_grant</c>).</summary>
  public static TokenRefreshResult SessionEnded(string error) => new(TokenRefreshOutcome.SessionEnded, null, error);

  /// <summary>The identity provider couldn't be asked.</summary>
  public static TokenRefreshResult Unavailable(string reason) => new(TokenRefreshOutcome.Unavailable, null, reason);
}