namespace Scrinium.API.Endpoints;

/// <summary>
/// The body of <c>GET /api/bundles/{id}/tags/addable</c> (POC-5): the active tags the caller may add to the document,
/// and when there are none, why (the "+ Add" tooltip).
/// </summary>
/// <param name="Tags">The tags, by name.</param>
/// <param name="Reason"><c>null</c> when <paramref name="Tags"/> isn't empty; else <c>NoTags</c>, <c>NotAllowed</c> or <c>AllApplied</c>.</param>
/// <param name="CanCreate">
/// Whether the caller may create a Tag from the picker (decision 11): Write on the document, and not an Import service.
/// With it, <c>NoTags</c> doesn't disable "+ Add": the picker opens with only its create entry.
/// </param>
public sealed record AddableTagsResponse(IReadOnlyList<TagResponse> Tags, string? Reason, bool CanCreate)
{
  /// <summary>The tag list is empty (with <c>CanCreate</c>, the caller can create the first one).</summary>
  public const string NoTags = "NoTags";

  /// <summary>The caller may add none of the tags (e.g. Read only).</summary>
  public const string NotAllowed = "NotAllowed";

  /// <summary>Every tag the caller may add is already on the document.</summary>
  public const string AllApplied = "AllApplied";

  /// <summary>
  /// Returns why nothing can be added, or <c>null</c> when something can: without active tags, or when the caller may add
  /// none of them (e.g. only Access tags others add), <see cref="NoTags"/> for a caller who may create a Tag, else
  /// <see cref="NotAllowed"/>; <see cref="AllApplied"/> when all allowed ones are on.
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException">A count is negative or larger than the one before it.</exception>
  public static string? ReasonFor(int activeCount, int allowedCount, int addableCount, bool canCreate)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(addableCount);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(addableCount, allowedCount);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(allowedCount, activeCount);
    // A writer facing only Access tags they may not add (POC-5b) can still create a Tag: NoTags, like an empty list.
    return activeCount == 0 || allowedCount == 0 ? (canCreate ? NoTags : NotAllowed)
      : addableCount == 0 ? AllApplied
      : null;
  }
}