namespace Scrinium.Core.Metadata;

/// <summary>
/// The payload of an <c>AccessTagRuleChanged</c> event (POC-5b): an Access tag's grants and delegation before and after
/// a change (empty before the tag was created). The re-apply (slice 4) reads only <see cref="TagId"/> and recomputes from
/// the current grants; the rest is the audit record.
/// </summary>
/// <param name="TagId">The Access tag.</param>
/// <param name="OldGrants">The grants before.</param>
/// <param name="NewGrants">The grants after.</param>
/// <param name="OldAdders">The groups that could add the tag before.</param>
/// <param name="NewAdders">The groups that may add it after.</param>
/// <param name="OldRemovers">The groups that could remove it before.</param>
/// <param name="NewRemovers">The groups that may remove it after.</param>
public sealed record AccessTagRuleChange(
  Guid TagId,
  IReadOnlyList<AccessTagGrantValues> OldGrants,
  IReadOnlyList<AccessTagGrantValues> NewGrants,
  IReadOnlyList<string> OldAdders,
  IReadOnlyList<string> NewAdders,
  IReadOnlyList<string> OldRemovers,
  IReadOnlyList<string> NewRemovers)
{
  /// <summary>Whether the grants changed (delegation changes need no re-apply).</summary>
  public bool GrantsChanged => !OldGrants.SequenceEqual(NewGrants);
}
