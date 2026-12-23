using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>
/// An Access tag's grants and delegation as the tagging rules see them (POC-5b), with the groups' display names for
/// the reasons and the "what changes" lines. Pure.
/// </summary>
/// <param name="TagId">The Access tag.</param>
/// <param name="Grants">Its grants.</param>
/// <param name="Adders">The groups that may add it without Manage.</param>
/// <param name="Removers">The groups that may remove it without Manage.</param>
public sealed record AccessTagRule(Identity TagId, IReadOnlyList<AccessTagRuleGrant> Grants, IReadOnlyList<AccessTagGroup> Adders, IReadOnlyList<AccessTagGroup> Removers)
{
  /// <summary>Builds the rule from a stored definition; a group without a known name shows its token.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static AccessTagRule From(AccessTagDefinition definition, IReadOnlyDictionary<string, string> groupNames)
  {
    ArgumentNullException.ThrowIfNull(definition);
    ArgumentNullException.ThrowIfNull(groupNames);
    string NameOf(string token) => groupNames.TryGetValue(token, out string? name) ? name : token;
    return new AccessTagRule(
      definition.Tag.Id,
      definition.Grants.Select(g => new AccessTagRuleGrant(g.Id, g.GroupToken, NameOf(g.GroupToken), g.Level, g.KeepReadAfterHandOff)).ToList(),
      definition.Adders.Select(t => new AccessTagGroup(t, NameOf(t))).ToList(),
      definition.Removers.Select(t => new AccessTagGroup(t, NameOf(t))).ToList());
  }
}