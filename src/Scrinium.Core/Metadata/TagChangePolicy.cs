using Scrinium.Core.Models;
using Scrinium.Core.Security;

namespace Scrinium.Core.Metadata;

/// <summary>
/// Decides whether a caller may add or remove one tag on one document (POC-5 decision 9, POC-5b decision 8). Every tag
/// change asks it, and the client shows only what it allows, so the rules have one home. A Tag needs Write. An Access
/// tag needs Manage, or Read plus one of the caller's groups among the tag's delegates for that change. Pure.
/// </summary>
public static class TagChangePolicy
{
  /// <summary>The reason given to a caller without Write (or, for an Access tag, without Read).</summary>
  public const string ReadOnlyReason = "You can view this document but not change it.";

  /// <summary>Decides on <paramref name="change"/> of <paramref name="tag"/> for a caller holding <paramref name="callerLevel"/> on the document.</summary>
  /// <param name="tag">The tag.</param>
  /// <param name="rule">The Access tag's grants and delegation; ignored for a Tag. <c>null</c> for an Access tag means no delegation.</param>
  /// <param name="change">Adding or removing it.</param>
  /// <param name="callerLevel">The caller's level on the document, or <c>null</c> when they have none.</param>
  /// <param name="callerTokens">The caller's tokens, matched against the delegates.</param>
  /// <exception cref="ArgumentNullException"><paramref name="tag"/> or <paramref name="callerTokens"/> is null.</exception>
  public static TagChangeDecision Allows(Tag tag, AccessTagRule? rule, TagChange change, AccessLevel? callerLevel, IReadOnlyCollection<string> callerTokens)
  {
    ArgumentNullException.ThrowIfNull(tag);
    ArgumentNullException.ThrowIfNull(callerTokens);
    if (!tag.IsAccess)
    {
      return AccessDecision.Allows(callerLevel, AccessLevel.Write) ? TagChangeDecision.Allow : TagChangeDecision.Refuse(ReadOnlyReason);
    }

    if (AccessDecision.Allows(callerLevel, AccessLevel.Manage))
    {
      return TagChangeDecision.Allow;
    }

    if (!AccessDecision.Allows(callerLevel, AccessLevel.Read))
    {
      return TagChangeDecision.Refuse(ReadOnlyReason);
    }

    IReadOnlyList<AccessTagGroup> delegates = rule is null ? [] : change == TagChange.Add ? rule.Adders : rule.Removers;
    HashSet<string> tokens = new(callerTokens, StringComparer.Ordinal);
    if (delegates.Any(d => tokens.Contains(d.Token)))
    {
      return TagChangeDecision.Allow;
    }

    string verb = change == TagChange.Add ? "add" : "remove";
    return TagChangeDecision.Refuse(delegates.Count == 0
      ? $"Only people with Manage on this document may {verb} this tag."
      : $"Only {JoinNames(delegates.Select(d => d.Name).ToList())} may {verb} this tag.");
  }

  // "Intake", "Intake or Coding", "Audit, Intake or Coding".
  private static string JoinNames(List<string> names) =>
    names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " or " + names[^1];
}