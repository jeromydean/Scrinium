namespace Scrinium.Client.Authentication;

/// <summary>
/// Runs one interactive sign-in at the identity provider and returns the tokens. The desktop app
/// implements it with an in-app web dialog; tests mock it.
/// </summary>
public interface ISignInFlow
{
  /// <summary>Signs the user in.</summary>
  /// <exception cref="SignInException">The sign-in failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException">The user closed the sign-in window, or <paramref name="ct"/> was cancelled.</exception>
  Task<SignInResult> SignInAsync(CancellationToken ct = default);
}