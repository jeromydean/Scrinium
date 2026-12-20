using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>One write to the search index: documents to add or replace, and documents to delete.</summary>
/// <param name="Sheets">The sheets to index, each under its current bundle.</param>
/// <param name="Bundles">The bundles to index, with their tokens loaded.</param>
/// <param name="SheetDeletes">The sheet documents to delete.</param>
/// <param name="BundleDeletes">The ids of the bundles whose documents to delete.</param>
public sealed record SearchIndexBatch(
  IReadOnlyList<SheetIndexEntry> Sheets,
  IReadOnlyList<Bundle> Bundles,
  IReadOnlyList<SheetDocumentKey> SheetDeletes,
  IReadOnlyList<Identity> BundleDeletes)
{
  /// <summary>A batch that writes nothing.</summary>
  public static SearchIndexBatch Empty { get; } = new([], [], [], []);

  /// <summary>Whether the batch writes nothing.</summary>
  public bool IsEmpty => Sheets.Count == 0 && Bundles.Count == 0 && SheetDeletes.Count == 0 && BundleDeletes.Count == 0;
}