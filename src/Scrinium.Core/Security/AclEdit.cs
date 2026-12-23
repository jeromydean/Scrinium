using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>
/// The rule of <c>PUT /api/bundles/{id}/access</c> (SEC-1, rows per source since POC-5b). Pure. It works on direct
/// rows: listed tokens get their direct row at their level (a row whose level changes becomes the person's);
/// direct rows from <see cref="AclSource.Person"/> that aren't listed go; other direct rows stay unless removed by
/// token. <see cref="AclSource.TagHandOff"/> rows stay unless removed by their grant id. <see cref="AclSource.TagGrant"/>
/// rows are never changed or removed: removing the tag takes them back (<see cref="AclEditError.FromTag"/>). A
/// bundle that had a Manage row must keep one.
/// </summary>
public static class AclEdit
{
  /// <summary>Applies the request to <paramref name="current"/>.</summary>
  /// <param name="current">The bundle's rows now.</param>
  /// <param name="requested">The tokens the person sets, each with its level.</param>
  /// <param name="removed">Tokens of direct rows from other sources to remove.</param>
  /// <param name="removedHandOffs">Grant ids of hand-off rows to remove (a tag grant row's id is refused).</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static AclEditResult Apply(IReadOnlyList<AccessEntry> current, IReadOnlyList<AclEditRequestEntry> requested, IReadOnlyCollection<string> removed, IReadOnlyCollection<Identity> removedHandOffs)
  {
    ArgumentNullException.ThrowIfNull(current);
    ArgumentNullException.ThrowIfNull(requested);
    ArgumentNullException.ThrowIfNull(removed);
    ArgumentNullException.ThrowIfNull(removedHandOffs);

    Dictionary<string, AccessLevel> wanted = new(StringComparer.Ordinal);
    foreach (AclEditRequestEntry entry in requested)
    {
      if (!wanted.TryAdd(entry.Token, entry.Level))
      {
        return AclEditResult.Failed(AclEditError.ListedTwice);
      }
    }

    HashSet<string> toRemove = new(removed, StringComparer.Ordinal);
    if (toRemove.Overlaps(wanted.Keys))
    {
      return AclEditResult.Failed(AclEditError.ListedAndRemoved);
    }

    // A token removed without a direct row, or a grant id, that only a tag gives: remove the tag instead.
    HashSet<Identity> handOffs = [.. removedHandOffs];
    foreach (AccessEntry entry in current.Where(e => e.Source == AclSource.TagGrant))
    {
      bool tokenOnlyFromTag = toRemove.Contains(entry.Token) && !current.Any(e => e.IsDirect && e.Token == entry.Token);
      if (tokenOnlyFromTag || (entry.RuleId is { } ruleId && handOffs.Contains(ruleId)))
      {
        return AclEditResult.Failed(AclEditError.FromTag, entry.TagId);
      }
    }

    List<AccessEntry> result = [];
    HashSet<string> direct = new(StringComparer.Ordinal);
    foreach (AccessEntry entry in current)
    {
      if (!entry.IsDirect)
      {
        bool removedHandOff = entry.Source == AclSource.TagHandOff && entry.RuleId is { } ruleId && handOffs.Contains(ruleId);
        if (!removedHandOff)
        {
          result.Add(entry);
        }

        continue;
      }

      direct.Add(entry.Token);
      if (wanted.TryGetValue(entry.Token, out AccessLevel level))
      {
        result.Add(level == entry.Level ? entry : entry with { Level = level, Source = AclSource.Person });
      }
      else if (entry.Source != AclSource.Person && !toRemove.Contains(entry.Token))
      {
        result.Add(entry);
      }
    }

    foreach (AclEditRequestEntry entry in requested)
    {
      if (!direct.Contains(entry.Token))
      {
        result.Add(new AccessEntry(entry.Token, entry.Level, AclSource.Person));
      }
    }

    // Tag rows are never Manage (grants stop at Write), so counting every row changes nothing in practice.
    bool hadManage = current.Any(e => e.Level == AccessLevel.Manage);
    if (hadManage && !result.Any(e => e.Level == AccessLevel.Manage))
    {
      return AclEditResult.Failed(AclEditError.LastManage);
    }

    return new AclEditResult(result, null);
  }
}
