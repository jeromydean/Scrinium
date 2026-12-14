using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Persistence.Repositories;

public class SheetRepository : ISheetRepository
{
  private readonly ScriniumDbContext _context;

  public SheetRepository(ScriniumDbContext context)
  {
    _context = context;
  }

  public async Task<Sheet?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    return await _context.Sheets.FindAsync(new object[] { id.Value }, ct);
  }

  public async Task<IEnumerable<Sheet>> GetAllAsync(CancellationToken ct = default)
  {
    return await _context.Sheets.ToListAsync(ct);
  }

  public async Task AddAsync(Sheet entity, CancellationToken ct = default)
  {
    await _context.Sheets.AddAsync(entity, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task UpdateAsync(Sheet entity, CancellationToken ct = default)
  {
    _context.Sheets.Update(entity);
    await _context.SaveChangesAsync(ct);
  }

  public async Task DeleteAsync(Identity id, CancellationToken ct = default)
  {
    Sheet? sheet = await GetByIdAsync(id, ct);
    if (sheet != null)
    {
      _context.Sheets.Remove(sheet);
      await _context.SaveChangesAsync(ct);
    }
  }

  public async Task<IEnumerable<Sheet>> GetByBundleIdAsync(Identity bundleId, CancellationToken ct = default)
  {
    return await _context.Sheets
      .Where(s => s.BundleId == bundleId)
      .OrderBy(s => s.SequenceNumber)
      .ToListAsync(ct);
  }
}