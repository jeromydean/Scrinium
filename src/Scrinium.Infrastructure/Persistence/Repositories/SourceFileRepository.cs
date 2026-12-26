using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

public sealed class SourceFileRepository : ISourceFileRepository
{
  private readonly ScriniumDbContext _context;

  public SourceFileRepository(ScriniumDbContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    _context = context;
  }

  public async Task<SourceFile?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);
    return await _context.SourceFiles.SingleOrDefaultAsync(f => f.Id == id, ct);
  }

  public async Task<IReadOnlyList<SourceFile>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);

    if (ids.Count == 0)
    {
      return [];
    }

    List<Identity> idList = ids.Distinct().ToList();
    return await _context.SourceFiles
      .AsNoTracking()
      .Where(f => idList.Contains(f.Id))
      .ToListAsync(ct);
  }

  public async Task<SourceFile?> FindOriginalByContentHashAsync(string contentHash, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
    return await _context.SourceFiles.FirstOrDefaultAsync(f => f.ContentHash == contentHash && f.ConvertedFromId == null, ct);
  }

  public async Task<SourceFile?> FindConversionAsync(Identity originalId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(originalId);
    return await _context.SourceFiles.SingleOrDefaultAsync(f => f.ConvertedFromId == originalId, ct);
  }

  public async Task AddAsync(SourceFile sourceFile, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFile);
    await _context.SourceFiles.AddAsync(sourceFile, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task UpdateAsync(SourceFile sourceFile, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFile);
    _context.SourceFiles.Update(sourceFile);
    await _context.SaveChangesAsync(ct);
  }

  public async Task<bool> ReopenIfFailedAsync(Identity sourceFileId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    int updated = await _context.SourceFiles
      .Where(f => f.Id == sourceFileId && f.Status == SourceFileStatus.Failed)
      .ExecuteUpdateAsync(s => s.SetProperty(f => f.Status, SourceFileStatus.Pending), ct);
    return updated == 1;
  }

  public async Task ReplacePageTextsAsync(Identity sourceFileId, IReadOnlyCollection<PageText> pageTexts, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentNullException.ThrowIfNull(pageTexts);
    if (pageTexts.Any(t => t.SourceFileId != sourceFileId))
    {
      throw new ArgumentException($"Every page text must belong to source file {sourceFileId}.", nameof(pageTexts));
    }

    await _context.PageTexts.Where(t => t.SourceFileId == sourceFileId).ExecuteDeleteAsync(ct);
    await _context.PageTexts.AddRangeAsync(pageTexts, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task<IReadOnlyList<PageText>> GetPageTextsAsync(Identity sourceFileId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    return await _context.PageTexts
      .AsNoTracking()
      .Where(t => t.SourceFileId == sourceFileId)
      .OrderBy(t => t.SourceIndex)
      .ToListAsync(ct);
  }

  public async Task UpsertPageTextsAsync(Identity sourceFileId, IReadOnlyCollection<PageText> pageTexts, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentNullException.ThrowIfNull(pageTexts);
    if (pageTexts.Any(t => t.SourceFileId != sourceFileId))
    {
      throw new ArgumentException($"Every page text must belong to source file {sourceFileId}.", nameof(pageTexts));
    }

    List<int> pages = pageTexts.Select(t => t.SourceIndex).ToList();
    if (pages.Distinct().Count() != pages.Count)
    {
      throw new ArgumentException("A page can be given only once.", nameof(pageTexts));
    }

    if (pages.Count == 0)
    {
      return;
    }

    await _context.PageTexts.Where(t => t.SourceFileId == sourceFileId && pages.Contains(t.SourceIndex)).ExecuteDeleteAsync(ct);

    // A text read through GetPageTextsAsync is not tracked, and one added here before is tracked under the
    // same key: detach any tracked copy of these pages so the new rows can be added.
    foreach (PageText tracked in _context.PageTexts.Local.Where(t => t.SourceFileId == sourceFileId && pages.Contains(t.SourceIndex)).ToList())
    {
      _context.Entry(tracked).State = EntityState.Detached;
    }

    await _context.PageTexts.AddRangeAsync(pageTexts, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task ReplaceMetadataAsync(Identity sourceFileId, IReadOnlyCollection<SourceFileMetadata> metadata, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentNullException.ThrowIfNull(metadata);
    if (metadata.Any(m => m.SourceFileId != sourceFileId))
    {
      throw new ArgumentException($"Every metadata pair must belong to source file {sourceFileId}.", nameof(metadata));
    }

    await _context.SourceFileMetadata.Where(m => m.SourceFileId == sourceFileId).ExecuteDeleteAsync(ct);
    await _context.SourceFileMetadata.AddRangeAsync(metadata, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task ReplacePageBarcodesAsync(Identity sourceFileId, IReadOnlyCollection<PageBarcode> barcodes, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentNullException.ThrowIfNull(barcodes);
    if (barcodes.Any(b => b.SourceFileId != sourceFileId))
    {
      throw new ArgumentException($"Every barcode must belong to source file {sourceFileId}.", nameof(barcodes));
    }

    await _context.PageBarcodes.Where(b => b.SourceFileId == sourceFileId).ExecuteDeleteAsync(ct);
    await _context.PageBarcodes.AddRangeAsync(barcodes, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task AddPageTextsAsync(IEnumerable<PageText> pageTexts, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(pageTexts);
    await _context.PageTexts.AddRangeAsync(pageTexts, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task AddMetadataAsync(IEnumerable<SourceFileMetadata> metadata, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(metadata);
    await _context.SourceFileMetadata.AddRangeAsync(metadata, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task<IReadOnlyList<SourceFileMetadata>> GetMetadataAsync(Identity sourceFileId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);

    // Metadata is stored on the original; a conversion reads its original's rows.
    Identity? convertedFromId = await _context.SourceFiles
      .Where(f => f.Id == sourceFileId)
      .Select(f => f.ConvertedFromId)
      .SingleOrDefaultAsync(ct);
    Identity ownerId = convertedFromId ?? sourceFileId;

    return await _context.SourceFileMetadata
      .Where(m => m.SourceFileId == ownerId)
      .OrderBy(m => m.Ordinal)
      .ToListAsync(ct);
  }

  public async Task<IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>>> GetMetadataForFilesAsync(IReadOnlyCollection<Identity> fileIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(fileIds);

    if (fileIds.Count == 0)
    {
      return new Dictionary<Identity, IReadOnlyList<SourceFileMetadata>>();
    }

    List<Identity> idList = fileIds.Distinct().ToList();
    List<SourceFileMetadata> rows = await _context.SourceFileMetadata
      .AsNoTracking()
      .Where(m => idList.Contains(m.SourceFileId))
      .ToListAsync(ct);

    return rows
      .GroupBy(m => m.SourceFileId)
      .ToDictionary(g => g.Key, g => (IReadOnlyList<SourceFileMetadata>)g.OrderBy(m => m.Ordinal).ToList());
  }
}