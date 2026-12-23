namespace Scrinium.Core.Security;

/// <summary>One principal token's level on a bundle and where the entry comes from.</summary>
/// <param name="Token">The principal token (<see cref="PrincipalTokens"/>).</param>
/// <param name="Level">What the token's principal may do.</param>
/// <param name="Source">Where the entry comes from.</param>
public sealed record AccessEntry(string Token, AccessLevel Level, AclSource Source)
{
  /// <summary>Returns one entry per distinct, non-blank token, each with <paramref name="level"/> and <paramref name="source"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public static IReadOnlyList<AccessEntry> ForTokens(IEnumerable<string> tokens, AccessLevel level, AclSource source)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    return PrincipalTokens.Normalize(tokens).Select(t => new AccessEntry(t, level, source)).ToList();
  }
}