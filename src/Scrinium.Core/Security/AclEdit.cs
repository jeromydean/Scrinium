namespace Scrinium.Core.Security;

/// <summary>
/// The rule of <c>PUT /api/bundles/{id}/access</c> (SEC-1). Pure. The request lists the entries a person
/// sets: listed tokens get their level (an entry whose level changes becomes the person's); entries from
/// <see cref="AclSource.Person"/> that aren't listed go; entries from other sources stay unless removed by
/// token. A bundle that had a Manage entry must keep one.
/// </summary>
public static class AclEdit
{
  /// <summary>Applies the request to <paramref name="current"/>.</summary>
  /// <param name="current">The bundle's entries now.</param>
  /// <param name="requested">The tokens the person sets, each with its level.</param>
  /// <param name="removed">Tokens of entries from other sources to remove.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static AclEditResult Apply(IReadOnlyList<AccessEntry> current, IReadOnlyList<AclEditRequestEntry> requested, IReadOnlyCollection<string> removed)
  {
    ArgumentNullException.ThrowIfNull(current);
    ArgumentNullException.ThrowIfNull(requested);
    ArgumentNullException.ThrowIfNull(removed);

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

    List<AccessEntry> result = [];
    HashSet<string> seen = new(StringComparer.Ordinal);
    foreach (AccessEntry entry in current)
    {
      seen.Add(entry.Token);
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
      if (!seen.Contains(entry.Token))
      {
        result.Add(new AccessEntry(entry.Token, entry.Level, AclSource.Person));
      }
    }

    bool hadManage = current.Any(e => e.Level == AccessLevel.Manage);
    if (hadManage && !result.Any(e => e.Level == AccessLevel.Manage))
    {
      return AclEditResult.Failed(AclEditError.LastManage);
    }

    return new AclEditResult(result, null);
  }
}