using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Stores Access tags with their grants and delegation (POC-5b). The tag's own name, colour, description and archived
/// state change through <see cref="ITagRepository"/>; this repository writes the tag at creation and its grants and
/// delegation, each change saved with its <c>AccessTagRuleChanged</c> event through AUDIT-0's request origin.
/// </summary>
public interface IAccessTagRepository
{
  /// <summary>Returns the Access tags by name, with their grants and delegation; archived ones only when <paramref name="includeArchived"/>.</summary>
  Task<IReadOnlyList<AccessTagDefinition>> ListAsync(bool includeArchived, CancellationToken ct = default);

  /// <summary>Returns the Access tag with <paramref name="tagId"/>, or <c>null</c> when there is none (or it is a Tag). Not tracked.</summary>
  Task<AccessTagDefinition?> GetAsync(Identity tagId, CancellationToken ct = default);

  /// <summary>
  /// Returns the rules (grants and delegation, with group display names) of the Access tags among
  /// <paramref name="tagIds"/>, archived ones included; Tags and unknown ids are left out.
  /// </summary>
  Task<IReadOnlyDictionary<Identity, AccessTagRule>> GetRulesAsync(IReadOnlyCollection<Identity> tagIds, CancellationToken ct = default);

  /// <summary>
  /// Counts, per Access tag among <paramref name="tagIds"/>, the bundles carrying it whose tag grant rows don't match
  /// its current grants (a missing row, a level that differs, or a row of a grant that no longer exists): the
  /// documents the background re-apply has still to bring in line (slice 4). Tags with none are left out.
  /// </summary>
  Task<IReadOnlyDictionary<Identity, int>> CountPendingAsync(IReadOnlyCollection<Identity> tagIds, CancellationToken ct = default);

  /// <summary>Returns the bundles carrying the tag, in id order.</summary>
  Task<IReadOnlyList<Identity>> ListBundlesCarryingAsync(Identity tagId, CancellationToken ct = default);

  /// <summary>Returns the Access tags, archived ones included, that one of <paramref name="tokens"/> may remove by delegation ("Routed to me").</summary>
  Task<IReadOnlyList<Identity>> ListRemovableByAsync(IReadOnlyCollection<string> tokens, CancellationToken ct = default);

  /// <summary>
  /// Adds an Access tag with its grants and delegation, with its <c>TagDefinitionChanged</c> (created) and
  /// <c>AccessTagRuleChanged</c> events, in one save.
  /// </summary>
  /// <returns><see cref="ListSaveStatus.Saved"/> or <see cref="ListSaveStatus.DuplicateName"/> (names are unique across both kinds).</returns>
  /// <exception cref="ArgumentException">The tag isn't an Access tag, or the grants or delegation break <see cref="AccessTagRules"/>.</exception>
  Task<ListSaveStatus> AddAsync(Tag tag, IReadOnlyList<AccessTagGrantSpec> grants, AccessTagDelegation delegation, CancellationToken ct = default);

  /// <summary>
  /// Makes the tag's grants match <paramref name="grants"/> (matched by group: a grant whose level or hand-off setting
  /// changes keeps its id and bumps its version; a group no longer listed loses its grant; a new group gets a new one),
  /// with an <c>AccessTagRuleChanged</c> event, by <paramref name="by"/>.
  /// </summary>
  /// <returns>
  /// <see cref="ListSaveStatus.Saved"/>, <see cref="ListSaveStatus.Unchanged"/> or <see cref="ListSaveStatus.NotFound"/>, with the tag as it is now.
  /// </returns>
  /// <exception cref="ArgumentException">The grants break <see cref="AccessTagRules"/>.</exception>
  Task<(ListSaveStatus Status, AccessTagDefinition? Tag)> ReplaceGrantsAsync(Identity tagId, IReadOnlyList<AccessTagGrantSpec> grants, Identity by, CancellationToken ct = default);

  /// <summary>Makes the tag's delegation match <paramref name="delegation"/>, with an <c>AccessTagRuleChanged</c> event. Like <see cref="ReplaceGrantsAsync"/>.</summary>
  /// <exception cref="ArgumentException">The delegation breaks <see cref="AccessTagRules"/>.</exception>
  Task<(ListSaveStatus Status, AccessTagDefinition? Tag)> ReplaceDelegationAsync(Identity tagId, AccessTagDelegation delegation, CancellationToken ct = default);
}