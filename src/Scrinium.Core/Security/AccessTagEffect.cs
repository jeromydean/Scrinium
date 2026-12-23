using Scrinium.Core.Metadata;

namespace Scrinium.Core.Security;

/// <summary>
/// Says what adding or removing Access tags changes on a document before it happens (POC-5b): per grant, whether its
/// group gains, already has, loses or keeps a level, and whether the caller loses a level or the document. Pure.
/// </summary>
public static class AccessTagEffect
{
  /// <summary>Describes one change of one Access tag.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IReadOnlyList<AccessTagEffectLine> Describe(AccessTagRule rule, TagChange change, IReadOnlyList<AccessEntry> currentRows, IReadOnlyCollection<string> callerTokens)
  {
    ArgumentNullException.ThrowIfNull(rule);
    return Describe([new AccessTagChangeRequest(rule, change)], currentRows, callerTokens);
  }

  /// <summary>
  /// Describes several changes on one document, applied in order (as <c>ChangeTagsAsync</c> applies them). Lines
  /// about the caller come first.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IReadOnlyList<AccessTagEffectLine> Describe(IReadOnlyList<AccessTagChangeRequest> changes, IReadOnlyList<AccessEntry> currentRows, IReadOnlyCollection<string> callerTokens)
  {
    ArgumentNullException.ThrowIfNull(changes);
    ArgumentNullException.ThrowIfNull(currentRows);
    ArgumentNullException.ThrowIfNull(callerTokens);

    List<AccessTagEffectLine> lines = [];
    IReadOnlyList<AccessEntry> rows = currentRows;
    foreach (AccessTagChangeRequest request in changes)
    {
      IReadOnlyList<AccessEntry> next = (request.Change == TagChange.Add ? AccessTagRows.ForAdd(request.Rule, rows) : AccessTagRows.ForRemove(request.Rule, rows)).Entries;
      foreach (AccessTagRuleGrant grant in request.Rule.Grants)
      {
        AccessLevel? before = AccessDecision.LevelFor(rows, [grant.GroupToken]);
        AccessLevel? after = AccessDecision.LevelFor(next, [grant.GroupToken]);
        if (request.Change == TagChange.Add)
        {
          lines.Add(before is { } held && held >= grant.Level
            ? new AccessTagEffectLine(AccessTagEffectKind.AlreadyHas, grant.GroupName, held)
            : new AccessTagEffectLine(AccessTagEffectKind.Gets, grant.GroupName, grant.Level));
          continue;
        }

        if (before is { } had && (after is null || after < had))
        {
          lines.Add(new AccessTagEffectLine(AccessTagEffectKind.Loses, grant.GroupName, had));
        }

        if (after is { } kept)
        {
          lines.Add(new AccessTagEffectLine(AccessTagEffectKind.Keeps, grant.GroupName, kept));
        }
      }

      rows = next;
    }

    AccessLevel? callerBefore = AccessDecision.LevelFor(currentRows, callerTokens);
    AccessLevel? callerAfter = AccessDecision.LevelFor(rows, callerTokens);
    List<AccessTagEffectLine> caller = [];
    if (callerBefore is { } was)
    {
      if (callerAfter is null)
      {
        caller.Add(new AccessTagEffectLine(AccessTagEffectKind.CallerLosesSight, null, null));
      }
      else if (callerAfter < was)
      {
        caller.Add(new AccessTagEffectLine(AccessTagEffectKind.CallerLoses, null, was));
      }
    }

    return [.. caller, .. lines.Distinct()];
  }

  /// <summary>Sums the lines of several documents: each distinct line once with its document count, the caller's lines first.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="perDocument"/> is null.</exception>
  public static IReadOnlyList<AccessTagEffectCount> Sum(IEnumerable<IReadOnlyList<AccessTagEffectLine>> perDocument)
  {
    ArgumentNullException.ThrowIfNull(perDocument);
    List<AccessTagEffectLine> order = [];
    Dictionary<AccessTagEffectLine, int> counts = [];
    foreach (IReadOnlyList<AccessTagEffectLine> lines in perDocument)
    {
      foreach (AccessTagEffectLine line in lines.Distinct())
      {
        if (counts.TryGetValue(line, out int count))
        {
          counts[line] = count + 1;
        }
        else
        {
          counts[line] = 1;
          order.Add(line);
        }
      }
    }

    return order.OrderBy(l => l.AboutCaller ? 0 : 1).Select(l => new AccessTagEffectCount(l, counts[l])).ToList();
  }
}