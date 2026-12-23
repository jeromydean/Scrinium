namespace Scrinium.Core.Security;

/// <summary>Validates an Access tag's grants and delegation (POC-5b). Pure; each method returns a message for a 400, or <c>null</c>.</summary>
public static class AccessTagRules
{
  /// <summary>The most grants an Access tag may have (keeps the routing map readable).</summary>
  public const int MaxGrants = 5;

  /// <summary>The message for a token that isn't a group's.</summary>
  public const string GroupsOnlyMessage = "Grants and delegation name groups only, never people or roles.";

  /// <summary>The message for a level other than Read or Write.</summary>
  public const string LevelMessage = "A grant's level is read or write; Delete and Manage stay with people.";

  /// <summary>The message for an Access tag without grants.</summary>
  public const string NoGrantsMessage = "An Access tag needs at least one grant.";

  /// <summary>The message for more than <see cref="MaxGrants"/> grants.</summary>
  public static readonly string TooManyGrantsMessage = "An Access tag has at most " + MaxGrants + " grants.";

  /// <summary>The message for a group granted twice.</summary>
  public const string DuplicateGroupMessage = "Each group can be granted once per Access tag.";

  /// <summary>Returns <c>true</c> when <paramref name="token"/> is a group's principal token.</summary>
  public static bool IsGroupToken(string? token) => PrincipalTokens.TryParse(token, out PrincipalKind kind, out _) && kind == PrincipalKind.Group;

  /// <summary>Returns <c>true</c> for the levels a tag may grant: Read and Write (decision 4).</summary>
  public static bool IsGrantLevel(AccessLevel level) => level is AccessLevel.Read or AccessLevel.Write;

  /// <summary>Checks a tag's grants: 1 to <see cref="MaxGrants"/>, groups only, each once, Read or Write.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="grants"/> is null.</exception>
  public static string? ValidateGrants(IReadOnlyList<AccessTagGrantSpec> grants)
  {
    ArgumentNullException.ThrowIfNull(grants);
    if (grants.Count == 0)
    {
      return NoGrantsMessage;
    }

    if (grants.Count > MaxGrants)
    {
      return TooManyGrantsMessage;
    }

    if (grants.Any(g => !IsGroupToken(g.GroupToken)))
    {
      return GroupsOnlyMessage;
    }

    if (grants.Any(g => !IsGrantLevel(g.Level)))
    {
      return LevelMessage;
    }

    return grants.Select(g => g.GroupToken).Distinct(StringComparer.Ordinal).Count() == grants.Count ? null : DuplicateGroupMessage;
  }

  /// <summary>Checks a tag's delegation: groups only (a group listed twice for one right counts once).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="delegation"/> is null.</exception>
  public static string? ValidateDelegation(AccessTagDelegation delegation)
  {
    ArgumentNullException.ThrowIfNull(delegation);
    return delegation.Add.Concat(delegation.Remove).All(IsGroupToken) ? null : GroupsOnlyMessage;
  }
}
