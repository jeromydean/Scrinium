using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One write to the search index: sheet documents to add or replace, sheet documents to delete, and
/// bundles whose sheets all leave the index. The index holds only sheets; each carries its bundle's id,
/// document number and read tokens.
/// </summary>
/// <param name="Sheets">The sheets to index, each under its current bundle.</param>
/// <param name="SheetDeletes">The sheet documents to delete.</param>
/// <param name="BundleDeletes">The ids of deleted bundles: every sheet document filed under one of them is deleted.</param>
public sealed record SearchIndexBatch(
  IReadOnlyList<SheetIndexEntry> Sheets,
  IReadOnlyList<SheetDocumentKey> SheetDeletes,
  IReadOnlyList<Identity> BundleDeletes)
{
  /// <summary>A batch that writes nothing.</summary>
  public static SearchIndexBatch Empty { get; } = new([], [], []);

  /// <summary>Whether the batch writes nothing.</summary>
  public bool IsEmpty => Sheets.Count == 0 && SheetDeletes.Count == 0 && BundleDeletes.Count == 0;
}