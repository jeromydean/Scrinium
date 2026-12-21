namespace Scrinium.SearchBenchmark.Data;

/// <summary>A user and their principal tokens, as <c>AccessTokens.FromClaims</c> would give them.</summary>
/// <param name="Index">The user's number, from 0.</param>
/// <param name="Tokens">The tokens; the first is the user token.</param>
public sealed record BenchUser(int Index, IReadOnlyList<string> Tokens)
{
  /// <summary>The <c>user_</c> token.</summary>
  public string UserToken => Tokens[0];

  /// <summary>The same groups under another user token: a different user with the same access, apart from user-token grants.</summary>
  /// <exception cref="ArgumentException"><paramref name="userToken"/> is blank.</exception>
  public BenchUser WithUserToken(string userToken)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(userToken);
    return this with { Tokens = [userToken, .. Tokens.Skip(1)] };
  }
}