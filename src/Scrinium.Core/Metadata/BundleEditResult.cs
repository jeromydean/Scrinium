namespace Scrinium.Core.Metadata;

/// <summary>What a change to a bundle's properties or tags answers (POC-5).</summary>
/// <param name="Status">The outcome.</param>
/// <param name="Properties">The properties as they are now; set for <see cref="BundleEditStatus.Ok"/> and <see cref="BundleEditStatus.Conflict"/>.</param>
/// <param name="Changes">The fields that changed (empty when nothing did, or for a tag change).</param>
/// <param name="Changed"><c>true</c> when something was saved (a tag really added or removed, a field really changed).</param>
/// <param name="Message">Why a change was refused, for a 400 or 403; otherwise <c>null</c>.</param>
public sealed record BundleEditResult(BundleEditStatus Status, BundleProperties? Properties, IReadOnlyList<Models.PropertyChange> Changes, bool Changed, string? Message)
{
  /// <summary>A refusal without properties.</summary>
  public static BundleEditResult Refused(BundleEditStatus status, string? message = null) => new(status, null, [], false, message);
}