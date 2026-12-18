namespace Scrinium.Client.Authentication;

/// <summary>How an attempt to renew the access token ended.</summary>
public enum TokenRefreshOutcome
{
  /// <summary>New tokens were issued.</summary>
  Renewed,

  /// <summary>The identity provider refused the refresh token: the session is over and the user must sign in again.</summary>
  SessionEnded,

  /// <summary>The identity provider couldn't be asked (network, timeout, server error); the session may still be valid.</summary>
  Unavailable,
}