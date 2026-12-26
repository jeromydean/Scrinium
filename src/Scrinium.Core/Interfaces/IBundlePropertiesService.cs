using Scrinium.Core.Access;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Changes a bundle's title, type, status, assignee, dates (WORK-1) and tags (POC-5). Each call is one transaction holding the bundle's lock; the
/// caller needs Write on the bundle (<c>access.manage-any</c> and <c>metadata.manage</c> don't grant it): a bundle
/// they can't see is <see cref="BundleEditStatus.NotFound"/>, one they see without Write
/// <see cref="BundleEditStatus.Forbidden"/>. Every real change writes its event with AUDIT-0's actor plus
/// <c>BundleIndexed</c>, so the index follows.
/// </summary>
public interface IBundlePropertiesService
{
  /// <summary>
  /// Sets the fields in <paramref name="change"/> when <paramref name="expectedVersion"/> is the stored properties
  /// version (else <see cref="BundleEditStatus.Conflict"/> with the current properties). Setting a field to its
  /// current value changes nothing, bumps nothing and writes no event. An unknown or archived type, an invalid
  /// title, a status the type doesn't use or an assignee that isn't a user or group is <see cref="BundleEditStatus.Invalid"/>.
  /// A new type without a status in the same change sets the status by <see cref="StatusRules.AfterTypeChange"/>.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<BundleEditResult> UpdateAsync(Identity bundleId, AccessCaller caller, long expectedVersion, BundlePropertiesChange change, CancellationToken ct = default);

  /// <summary>
  /// Updates without a version check (last write wins): for an explicit choice over many documents (POC-5's bulk
  /// "Set type"). Still bumps the version, so an open inspector notices.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<BundleEditResult> UpdateUncheckedAsync(Identity bundleId, AccessCaller caller, BundlePropertiesChange change, CancellationToken ct = default);

  /// <summary>
  /// Adds a tag; adding one already there succeeds and writes nothing. An archived tag is
  /// <see cref="BundleEditStatus.Invalid"/>; <see cref="TagChangePolicy"/>'s refusal is
  /// <see cref="BundleEditStatus.Forbidden"/> with its reason. Doesn't touch the version.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<BundleEditResult> AddTagAsync(Identity bundleId, AccessCaller caller, Identity tagId, CancellationToken ct = default);

  /// <summary>Removes a tag (archived ones too); removing one that isn't there succeeds and writes nothing. Like <see cref="AddTagAsync"/>.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  Task<BundleEditResult> RemoveTagAsync(Identity bundleId, AccessCaller caller, Identity tagId, CancellationToken ct = default);

  /// <summary>
  /// Adds and removes several tags on one bundle in one transaction (POC-5's bulk Tag): tags already there or already
  /// gone are left out of the result. Every change must be allowed: an unknown tag
  /// (<see cref="BundleEditStatus.TagNotFound"/>), an archived tag to add (<see cref="BundleEditStatus.Invalid"/>) or a
  /// change <see cref="TagChangePolicy"/> refuses (<see cref="BundleEditStatus.Forbidden"/>) changes nothing on it.
  /// Each change writes the same events as <see cref="AddTagAsync"/> and <see cref="RemoveTagAsync"/>, with one
  /// <c>BundleIndexed</c>.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">A tag is both added and removed.</exception>
  Task<BundleTagsResult> ChangeTagsAsync(Identity bundleId, AccessCaller caller, IReadOnlyCollection<Identity> add, IReadOnlyCollection<Identity> remove, CancellationToken ct = default);
}