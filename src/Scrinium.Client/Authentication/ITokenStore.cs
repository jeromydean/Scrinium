namespace Scrinium.Client.Authentication;

/// <summary>Holds the signed-in user's tokens while the app runs.</summary>
public interface ITokenStore
{
  /// <summary>
  /// The current session, or <c>null</c> when there is none. A session whose access token has
  /// expired is returned only when it has a refresh token that can renew it.
  /// </summary>
  TokenSession? Current { get; }

  /// <summary>Replaces the current session.</summary>
  void Save(TokenSession session);

  /// <summary>
  /// Replaces <paramref name="expected"/> with <paramref name="replacement"/> (or clears it when
  /// <c>null</c>), but only if <paramref name="expected"/> is still the stored session.
  /// </summary>
  /// <returns><c>false</c> when another session was saved, or the session was cleared, in the meantime.</returns>
  bool Replace(TokenSession expected, TokenSession? replacement);

  /// <summary>Forgets the current session.</summary>
  void Clear();
}