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

  public async Task<SourceFile?> FindOriginalByContentHashAsync(string contentHash, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
    return await _context.SourceFiles.FirstOrDefaultAsync(f => f.ContentHash == contentHash && f.ConvertedFromId == null, ct);
  }

  public async Task AddAsync(SourceFile sourceFile, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sourceFile);
    await _context.SourceFiles.AddAsync(sourceFile, ct);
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
}