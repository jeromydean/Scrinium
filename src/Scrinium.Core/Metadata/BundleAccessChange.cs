namespace Scrinium.Core.Metadata;

/// <summary>
/// The payload of a <c>BundleAccessChanged</c> event an Access tag causes (POC-5b): the rows it added and removed, the
/// tag and why. Written next to <c>BundleTagged</c> / <c>BundleUntagged</c> (or by the re-apply), with the same actor.
/// </summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="TagId">The Access tag.</param>
/// <param name="Cause">A <see cref="BundleAccessCause"/> value.</param>
/// <param name="Added">The rows added (a changed level shows as removed and added).</param>
/// <param name="Removed">The rows removed.</param>
/// <param name="RuleChangeId">For <see cref="BundleAccessCause.RuleChanged"/>, the id of the <c>AccessTagRuleChanged</c> event; else <c>null</c>.</param>
public sealed record BundleAccessChange(Guid BundleId, Guid TagId, string Cause, IReadOnlyList<AclRowValues> Added, IReadOnlyList<AclRowValues> Removed, Guid? RuleChangeId = null);