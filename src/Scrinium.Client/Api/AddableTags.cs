namespace Scrinium.Client.Api;

/// <summary>The tags the user may add to a document (POC-5), and when there are none, why.</summary>
/// <param name="Tags">The active tags not on the document that the user may add.</param>
/// <param name="Reason"><see cref="NoTags"/>, <see cref="NotAllowed"/>, <see cref="AllApplied"/>, or <c>null</c> when tags are offered.</param>
public sealed record AddableTags(IReadOnlyList<TagSummary> Tags, string? Reason)
{
  /// <summary>No tags exist yet.</summary>
  public const string NoTags = "NoTags";

  /// <summary>The user may not add tags to this document.</summary>
  public const string NotAllowed = "NotAllowed";

  /// <summary>Every tag is already on the document.</summary>
  public const string AllApplied = "AllApplied";
}