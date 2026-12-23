namespace Scrinium.Client.Api;

/// <summary>The tags the user may add to a document (POC-5), and when there are none, why.</summary>
/// <param name="Tags">The active tags not on the document that the user may add.</param>
/// <param name="Reason"><see cref="NoTags"/>, <see cref="NotAllowed"/>, <see cref="AllApplied"/>, or <c>null</c> when tags are offered.</param>
/// <param name="CanCreate">Whether the user may create a tag from the picker (decision 11); then <see cref="NoTags"/> doesn't disable "+ Add".</param>
public sealed record AddableTags(IReadOnlyList<TagSummary> Tags, string? Reason, bool CanCreate = false)
{
  /// <summary>No tags exist yet.</summary>
  public const string NoTags = "NoTags";

  /// <summary>The user may not add tags to this document.</summary>
  public const string NotAllowed = "NotAllowed";

  /// <summary>Every tag is already on the document.</summary>
  public const string AllApplied = "AllApplied";
}