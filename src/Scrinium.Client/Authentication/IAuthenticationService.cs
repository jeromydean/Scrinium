namespace Scrinium.Client.Authentication;

/// <summary>Signs the user in and out and tells who is signed in.</summary>
public interface IAuthenticationService
{
  /// <summary>Raised after a successful sign-in, after a sign-out, and when the session ends on its own.</summary>
  event EventHandler? SignedInChanged;

  /// <summary>
  /// Raised when the identity provider refused to renew the session (idle too long, revoked, or at
  /// its maximum lifespan), so the user must sign in again. It can be raised on any thread.
  /// </summary>
  event EventHandler? SessionEnded;

  /// <summary><c>true</c> while a session exists: its access token is valid or can be renewed.</summary>
  bool IsSignedIn { get; }

  /// <summary>The signed-in user's name, or <c>null</c> when nobody is signed in or the name is unknown.</summary>
  string? CurrentUser { get; }

  /// <summary>
  /// When the session ends if the app is not used, or <c>null</c> when nobody is signed in or it is unknown
  /// (UI-29). It moves forward each time the session is renewed.
  /// </summary>
  DateTimeOffset? SessionEndsAt { get; }

  /// <summary>Runs the interactive sign-in and keeps the tokens.</summary>
  /// <exception cref="SignInException">The sign-in failed.</exception>
  /// <exception cref="OperationCanceledException">The user closed the sign-in window, or <paramref name="ct"/> was cancelled.</exception>
  Task SignInAsync(CancellationToken ct = default);

  /// <summary>
  /// Renews the access token now, however long it is still valid, so the API reads the user's groups and roles again
  /// (UI-33). Joins a renewal that is already running. A refused refresh token ends the session
  /// (<see cref="SessionEnded"/>).
  /// </summary>
  /// <returns>
  /// <c>true</c> when a new access token was stored; <c>false</c> when nobody is signed in, the session has no refresh
  /// token, the session ended, or the identity provider can't be reached now.
  /// </returns>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled; the renewal itself goes on.</exception>
  Task<bool> RenewAsync(CancellationToken ct = default);

  /// <summary>
  /// Forgets the tokens and raises <see cref="SignedInChanged"/> before the method first waits, then
  /// revokes the refresh token at the identity provider (best effort; a failure is logged, not thrown).
  /// </summary>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled during the revocation.</exception>
  Task SignOutAsync(CancellationToken ct = default);
}