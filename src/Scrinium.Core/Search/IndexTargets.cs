namespace Scrinium.Core.Search;

/// <summary>
/// Which indexes an index update goes to (ADMIN-1): the live index (through the alias) and, during a rebuild, the
/// new index too. While the live index's mapping is out of date only the new index is written.
/// </summary>
/// <param name="Live">Write to the live index through the alias.</param>
/// <param name="RebuildIndex">The concrete index a rebuild is building, or <c>null</c>.</param>
public sealed record IndexTargets(bool Live, string? RebuildIndex)
{
  /// <summary>Only the live index: the normal case.</summary>
  public static IndexTargets LiveOnly { get; } = new(true, null);

  /// <summary>Only <paramref name="index"/> (the rebuild's backfill).</summary>
  /// <exception cref="ArgumentException"><paramref name="index"/> is blank.</exception>
  public static IndexTargets Only(string index)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    return new IndexTargets(false, index);
  }

  /// <summary><c>true</c> when nothing is written.</summary>
  public bool IsEmpty => !Live && RebuildIndex is null;

  /// <summary>
  /// Where the indexer writes now: the live index unless its mapping is out of date, plus the active rebuild's
  /// target while it is building or finishing.
  /// </summary>
  /// <param name="liveMappingOutOfDate"><c>true</c> while the live index's mapping is out of date.</param>
  /// <param name="active">The active rebuild, or <c>null</c>.</param>
  public static IndexTargets For(bool liveMappingOutOfDate, SearchIndexRebuild? active) =>
    new(!liveMappingOutOfDate, active is { WritesToTarget: true } ? active.TargetIndex : null);
}