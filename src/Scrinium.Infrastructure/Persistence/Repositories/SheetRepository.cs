using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

public sealed class SheetRepository : ISheetRepository
{
  private readonly ScriniumDbContext _context;
  private readonly IAclRepository _aclRepository;

  public SheetRepository(ScriniumDbContext context, IAclRepository aclRepository)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(aclRepository);
    _context = context;
    _aclRepository = aclRepository;
  }

  public async Task<Sheet?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);

    Sheet? sheet = await _context.Sheets.SingleOrDefaultAsync(s => s.Id == id, ct);
    if (sheet is not null && sheet.IsRoot)
    {
      // Only roots have ACL rows; a child's access is decided by its root.
      sheet.SetAllowedAccessTokens(await _aclRepository.GetTokensForResourceAsync(id, ct));
    }

    return sheet;
  }

  public async Task<IReadOnlyList<Sheet>> GetChildrenAsync(Identity rootId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(rootId);

    return await _context.Sheets
      .Where(s => s.ParentSheetId == rootId)
      .OrderBy(s => s.SequenceNumber)
      .ToListAsync(ct);
  }

  public async Task<bool> HasChildrenAsync(Identity rootId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(rootId);
    return await _context.Sheets.AnyAsync(s => s.ParentSheetId == rootId, ct);
  }

  public async Task<int> GetNextSequenceNumberAsync(Identity rootId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(rootId);

    int? max = await _context.Sheets
      .Where(s => s.ParentSheetId == rootId)
      .MaxAsync(s => (int?)s.SequenceNumber, ct);
    return (max ?? 0) + 1;
  }

  public async Task AddAsync(Sheet sheet, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheet);
    await _context.Sheets.AddAsync(sheet, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task UpdateAsync(Sheet sheet, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(sheet);
    _context.Sheets.Update(sheet);
    await _context.SaveChangesAsync(ct);
  }
}