namespace Scrinium.Client;

/// <summary>The result of probing the Scrinium API.</summary>
public enum ApiStatus
{
  /// <summary>The API answered with a success status.</summary>
  Reachable,

  /// <summary>The API is up but needs a signed-in user (it answered 401).</summary>
  SignInRequired,

  /// <summary>The API answered with an error status.</summary>
  Error,

  /// <summary>The API could not be reached (connection failure or timeout).</summary>
  Unreachable,
}