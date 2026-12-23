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
