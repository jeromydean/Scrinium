namespace Scrinium.Core.Security;

/// <summary>Decides what a caller may do with a bundle from its ACL entries (SEC-1). Pure.</summary>
public static class AccessDecision
{
  /// <summary>Returns the highest level any of <paramref name="callerTokens"/> holds, or <c>null</c> when none holds any.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static AccessLevel? LevelFor(IEnumerable<AccessEntry> entries, IEnumerable<string> callerTokens)
  {
    ArgumentNullException.ThrowIfNull(entries);
    ArgumentNullException.ThrowIfNull(callerTokens);

    HashSet<string> tokens = new(PrincipalTokens.Normalize(callerTokens), StringComparer.Ordinal);
    AccessLevel? best = null;
    foreach (AccessEntry entry in entries)
    {
      if (tokens.Contains(entry.Token) && (best is null || entry.Level > best))
      {
        best = entry.Level;
      }
    }

    return best;
  }

  /// <summary>Returns <c>true</c> when <paramref name="level"/> is at least <paramref name="required"/>.</summary>
  public static bool Allows(AccessLevel? level, AccessLevel required) => level is { } held && held >= required;
}