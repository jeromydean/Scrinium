using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Metadata;

/// <summary>Whether someone a document is assigned to can open it (WORK-1). Pure.</summary>
public static class AssigneeAccess
{
  /// <summary>Whether a principal of <paramref name="kind"/> may be assigned: people and groups, never roles or services.</summary>
  public static bool CanBeAssigned(PrincipalKind kind) => kind is PrincipalKind.User or PrincipalKind.Group;

  /// <summary>
  /// Returns <c>true</c> when the principal or one of its groups is on the access list. Group memberships are as of the
  /// person's last sign-in, so <c>false</c> means "may not be able to open it".
  /// </summary>
  /// <param name="accessTokens">The tokens of the document's access list.</param>
  /// <param name="principal">The person or group.</param>
  /// <param name="groupIds">The stored groups of a person; ignored for a group.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static bool MayOpen(IEnumerable<string> accessTokens, Principal principal, IEnumerable<Identity> groupIds)
  {
    ArgumentNullException.ThrowIfNull(accessTokens);
    ArgumentNullException.ThrowIfNull(principal);
    ArgumentNullException.ThrowIfNull(groupIds);
    List<string> tokens = [];
    if (PrincipalTokens.For(principal.Kind, principal.Id) is { } own)
    {
      tokens.Add(own);
    }

    if (principal.Kind == PrincipalKind.User)
    {
      tokens.AddRange(groupIds.Select(PrincipalTokens.ForGroup));
    }

    return PrincipalTokens.Grants(accessTokens, tokens);
  }
}