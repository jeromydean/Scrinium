namespace Scrinium.Client.Authentication;

/// <summary>Signs the user in and out and tells who is signed in.</summary>
public interface IAuthenticationService
{
  /// <summary>Raised after a successful sign-in and after a sign-out.</summary>
  event EventHandler? SignedInChanged;

  /// <summary><c>true</c> while a session with an unexpired token exists.</summary>
  bool IsSignedIn { get; }

  /// <summary>The signed-in user's name, or <c>null</c> when nobody is signed in or the name is unknown.</summary>
  string? CurrentUser { get; }

  /// <summary>Runs the interactive sign-in and keeps the token.</summary>
  /// <exception cref="SignInException">The sign-in failed.</exception>
  /// <exception cref="OperationCanceledException">The user closed the sign-in window, or <paramref name="ct"/> was cancelled.</exception>
  Task SignInAsync(CancellationToken ct = default);

  /// <summary>Forgets the token.</summary>
  void SignOut();
}