using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Security;

/// <summary>
/// Computes a bundle's ACL rows when an Access tag is added or removed, or its grants change (POC-5b). Pure: the
/// caller stores <see cref="AccessRowChange.Entries"/>. Direct rows are never touched.
/// </summary>
public static class AccessTagRows
{
  /// <summary>
  /// Adding the tag: one <see cref="AclSource.TagGrant"/> row per grant. A <see cref="AclSource.TagHandOff"/> row of
  /// one of the tag's grants goes, because the grant covers it.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static AccessRowChange ForAdd(AccessTagRule rule, IReadOnlyList<AccessEntry> current)
  {
    ArgumentNullException.ThrowIfNull(rule);
    ArgumentNullException.ThrowIfNull(current);
    HashSet<Identity> grantIds = [.. rule.Grants.Select(g => g.Id)];
    List<AccessEntry> kept = current.Where(e => !(e.Source == AclSource.TagHandOff && e.RuleId is { } id && grantIds.Contains(id))).ToList();
    return Diff(current, Reconcile(rule, kept).Entries);
  }

  /// <summary>
  /// Removing the tag: its <see cref="AclSource.TagGrant"/> rows go. Each grant with "keep Read after hand-off" leaves
  /// a <see cref="AclSource.TagHandOff"/> Read row, but only when the group then has no other row at Read or above.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static AccessRowChange ForRemove(AccessTagRule rule, IReadOnlyList<AccessEntry> current)
  {
    ArgumentNullException.ThrowIfNull(rule);
    ArgumentNullException.ThrowIfNull(current);
    List<AccessEntry> after = current.Where(e => !(e.Source == AclSource.TagGrant && e.TagId == rule.TagId)).ToList();
    foreach (AccessTagRuleGrant grant in rule.Grants.Where(g => g.KeepReadAfterHandOff))
    {
      if (!after.Any(e => e.Token == grant.GroupToken && e.Level >= AccessLevel.Read))
      {
        after.Add(new AccessEntry(grant.GroupToken, AccessLevel.Read, AclSource.TagHandOff, grant.Id, rule.TagId));
      }
    }

    return Diff(current, after);
  }

  /// <summary>
  /// Brings the tag's <see cref="AclSource.TagGrant"/> rows in line with its current grants on a bundle carrying it
  /// (slice 4's re-apply): missing rows are added, levels follow, rows of grants that no longer exist go (leaving no
  /// hand-off Read). Hand-off rows stay. Running it twice changes nothing the second time.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static AccessRowChange Reconcile(AccessTagRule rule, IReadOnlyList<AccessEntry> current)
  {
    ArgumentNullException.ThrowIfNull(rule);
    ArgumentNullException.ThrowIfNull(current);
    List<AccessEntry> after = current.Where(e => !(e.Source == AclSource.TagGrant && e.TagId == rule.TagId)).ToList();
    after.AddRange(rule.Grants.Select(g => new AccessEntry(g.GroupToken, g.Level, AclSource.TagGrant, g.Id, rule.TagId)));
    return Diff(current, after);
  }

  // Rows are compared whole: a changed level shows as the old row removed and the new one added. The order of the
  // rows that stay is kept.
  private static AccessRowChange Diff(IReadOnlyList<AccessEntry> before, IReadOnlyList<AccessEntry> after)
  {
    List<AccessEntry> added = after.Where(e => !before.Contains(e)).ToList();
    List<AccessEntry> removed = before.Where(e => !after.Contains(e)).ToList();
    if (added.Count == 0 && removed.Count == 0)
    {
      return new AccessRowChange(before, [], []);
    }

    return new AccessRowChange(after, added, removed);
  }
}