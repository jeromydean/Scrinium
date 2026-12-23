using Scrinium.Core.Audit;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Brings the documents carrying an Access tag in line with its current grants after an admin changed them (POC-5b
/// slice 4). It recomputes each bundle's tag rows from the grants as they are now, not from the change, so retries and
/// two quick edits converge. Each bundle is one transaction under its lock; one whose rows changed gets a
/// <c>BundleAccessChanged</c> (cause <c>rule_changed</c>) and a <c>BundleIndexed</c>, with the admin's actor.
/// </summary>
public interface IAccessTagReapplyService
{
  /// <summary>Re-applies the tag's grants to every bundle carrying it.</summary>
  /// <param name="tagId">The Access tag.</param>
  /// <param name="ruleChangeId">The <c>AccessTagRuleChanged</c> event that asked for it, recorded on each access event.</param>
  /// <param name="actor">The admin who changed the grants.</param>
  /// <param name="ct">Cancels the work; bundles already done stay done.</param>
  /// <returns>How many bundles changed.</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<int> ReapplyAsync(Identity tagId, Identity ruleChangeId, Actor actor, CancellationToken ct = default);
}