using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One write to the search index: sheet documents and bundle entries to add or replace, ones to delete, and
/// bundles that leave the index altogether. Each sheet carries its bundle's id, document number and read tokens;
/// a bundle's entry (SEARCH-24) holds the bundle's fields and those of all its sheets.
/// </summary>
/// <param name="Sheets">The sheets to index, each under its current bundle.</param>
/// <param name="SheetDeletes">The sheet documents to delete.</param>
/// <param name="BundleDeletes">The ids of deleted bundles: every sheet document filed under one of them, and its entry, is deleted.</param>
public sealed record SearchIndexBatch(
  IReadOnlyList<SheetIndexEntry> Sheets,
  IReadOnlyList<SheetDocumentKey> SheetDeletes,
  IReadOnlyList<Identity> BundleDeletes)
{
  /// <summary>A batch that writes nothing.</summary>
  public static SearchIndexBatch Empty { get; } = new([], [], []);

  /// <summary>The bundles whose entries are written, each with all its sheets.</summary>
  public IReadOnlyList<BundleIndexEntry> Bundles { get; init; } = [];

  /// <summary>The ids of bundles whose entry is deleted while their sheet documents are left alone: a bundle without sheets has no entry.</summary>
  public IReadOnlyList<Identity> BundleEntryDeletes { get; init; } = [];

  /// <summary>Whether the batch writes nothing.</summary>
  public bool IsEmpty =>
    Sheets.Count == 0 && SheetDeletes.Count == 0 && BundleDeletes.Count == 0 && Bundles.Count == 0 && BundleEntryDeletes.Count == 0;
}