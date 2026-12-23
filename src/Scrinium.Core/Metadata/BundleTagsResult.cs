using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Metadata;

/// <summary>What adding and removing several tags on one bundle answers (POC-5's bulk Tag).</summary>
/// <param name="Status">The outcome: <see cref="BundleEditStatus.Ok"/>, or the refusal for the whole bundle (nothing changed).</param>
/// <param name="Added">The tags really added (not those already there).</param>
/// <param name="Removed">The tags really removed (not those already gone).</param>
/// <param name="Message">Why it was refused; otherwise <c>null</c>.</param>
public sealed record BundleTagsResult(BundleEditStatus Status, IReadOnlyList<Identity> Added, IReadOnlyList<Identity> Removed, string? Message)
{
  /// <summary><c>true</c> when a tag was really added or removed.</summary>
  public bool Changed => Added.Count > 0 || Removed.Count > 0;

  /// <summary>A refusal for the whole bundle.</summary>
  public static BundleTagsResult Refused(BundleEditStatus status, string? message = null) => new(status, [], [], message);
}