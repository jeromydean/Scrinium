using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Search;

/// <summary>
/// Builds the search index entries of sheets from what PostgreSQL holds now: each sheet with its bundle's
/// document number, access tokens, title, document type, status, assignee, dates, tags and page count, and its original file's name, type, size and metadata (following a
/// conversion to its original). The indexer and the rebuild's backfill (ADMIN-1) both use it, so a rebuilt
/// index holds exactly what the indexer would write. It costs at most four reads (files, missing
/// originals, metadata, page counts).
/// </summary>
public sealed class SheetIndexEntryBuilder
{
  private readonly ISourceFileRepository _sourceFileRepository;
  private readonly ISheetRepository _sheetRepository;

  /// <summary>Creates the builder.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SheetIndexEntryBuilder(ISourceFileRepository sourceFileRepository, ISheetRepository sheetRepository)
  {
    ArgumentNullException.ThrowIfNull(sourceFileRepository);
    ArgumentNullException.ThrowIfNull(sheetRepository);
    _sourceFileRepository = sourceFileRepository;
    _sheetRepository = sheetRepository;
  }

  /// <summary>Builds the entry of every sheet in <paramref name="sheets"/>; <paramref name="bundles"/> must hold their bundles.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public async Task<SheetIndexEntries> BuildAsync(IReadOnlyCollection<Sheet> sheets, IReadOnlyDictionary<Identity, Bundle> bundles, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    ArgumentNullException.ThrowIfNull(bundles);

    Dictionary<Identity, string> problems = new();
    Dictionary<Identity, SheetIndexEntry> entries = new();
    if (sheets.Count == 0)
    {
      return new SheetIndexEntries(entries, problems);
    }

    Dictionary<Identity, SourceFile> originals = await LoadOriginalsAsync(sheets, problems, ct);
    IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>> metadata = originals.Count == 0
      ? new Dictionary<Identity, IReadOnlyList<SourceFileMetadata>>()
      : await _sourceFileRepository.GetMetadataForFilesAsync(originals.Values.Select(f => f.Id).Distinct().ToList(), ct);
    IReadOnlyDictionary<Identity, int> pageCounts = originals.Count == 0
      ? new Dictionary<Identity, int>()
      : await _sheetRepository.CountInBundlesAsync(sheets.Select(s => s.BundleId).Distinct().ToList(), ct);

    foreach (Sheet sheet in sheets)
    {
      if (!originals.TryGetValue(sheet.Id, out SourceFile? original))
      {
        continue;
      }

      if (!bundles.TryGetValue(sheet.BundleId, out Bundle? bundle))
      {
        problems[sheet.Id] = $"Bundle {sheet.BundleId.Value} of sheet {sheet.Id.Value} was not found.";
        continue;
      }

      List<MetadataEntry> rows = metadata.TryGetValue(original.Id, out IReadOnlyList<SourceFileMetadata>? stored)
        ? stored.Select(r => new MetadataEntry(r.Key, r.Value)).ToList()
        : [];
      entries[sheet.Id] = new SheetIndexEntry(sheet, bundle.DocumentNumber, original, rows, bundle.AllowedAccessTokens, bundle.Title, bundle.DocumentTypeId, bundle.TagIds,
        pageCounts.TryGetValue(sheet.BundleId, out int pageCount) ? pageCount : null)
      {
        StatusId = bundle.StatusId,
        AssignedToId = bundle.AssignedToId,
        DocumentDate = bundle.DocumentDate,
        DueDate = bundle.DueDate,
        ExpiresDate = bundle.ExpiresDate,
      };
    }

    return new SheetIndexEntries(entries, problems);
  }

  // Maps each sheet id to its original file: its own source file, or the file a conversion was made from.
  // A sheet whose file (or original) is missing gets a problem instead.
  private async Task<Dictionary<Identity, SourceFile>> LoadOriginalsAsync(IReadOnlyCollection<Sheet> sheets, Dictionary<Identity, string> problems, CancellationToken ct)
  {
    Dictionary<Identity, SourceFile> originals = new();
    Dictionary<Identity, SourceFile> files = (await _sourceFileRepository.GetByIdsAsync(sheets.Select(s => s.SourceFileId).Distinct().ToList(), ct))
      .ToDictionary(f => f.Id);
    List<Identity> missingOriginalIds = files.Values
      .Select(f => f.ConvertedFromId)
      .OfType<Identity>()
      .Where(id => !files.ContainsKey(id))
      .Distinct()
      .ToList();
    if (missingOriginalIds.Count > 0)
    {
      foreach (SourceFile original in await _sourceFileRepository.GetByIdsAsync(missingOriginalIds, ct))
      {
        files[original.Id] = original;
      }
    }

    foreach (Sheet sheet in sheets)
    {
      if (!files.TryGetValue(sheet.SourceFileId, out SourceFile? file))
      {
        problems[sheet.Id] = $"Source file {sheet.SourceFileId.Value} of sheet {sheet.Id.Value} was not found.";
      }
      else if (file.ConvertedFromId is not Identity originalId)
      {
        originals[sheet.Id] = file;
      }
      else if (files.TryGetValue(originalId, out SourceFile? original))
      {
        originals[sheet.Id] = original;
      }
      else
      {
        problems[sheet.Id] = $"Original file {originalId.Value} of conversion {file.Id.Value} was not found.";
      }
    }

    return originals;
  }
}