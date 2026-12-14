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

public class BundleRepository : IBundleRepository
{
  private readonly ScriniumDbContext _context;

  public BundleRepository(ScriniumDbContext context)
  {
    _context = context;
  }

  public async Task<Bundle?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    return await _context.Bundles.FindAsync(new object[] { id.Value }, ct);
  }

  public async Task<IEnumerable<Bundle>> GetAllAsync(CancellationToken ct = default)
  {
    return await _context.Bundles.ToListAsync(ct);
  }

  public async Task AddAsync(Bundle entity, CancellationToken ct = default)
  {
    await _context.Bundles.AddAsync(entity, ct);
    await _context.SaveChangesAsync(ct);
  }

  public async Task UpdateAsync(Bundle entity, CancellationToken ct = default)
  {
    _context.Bundles.Update(entity);
    await _context.SaveChangesAsync(ct);
  }

  public async Task DeleteAsync(Identity id, CancellationToken ct = default)
  {
    Bundle? bundle = await GetByIdAsync(id, ct);
    if (bundle != null)
    {
      _context.Bundles.Remove(bundle);
      await _context.SaveChangesAsync(ct);
    }
  }

  public async Task<Bundle?> GetWithSheetsAsync(Identity id, CancellationToken ct = default)
  {
    return await _context.Bundles
      .Include(b => b.Sheets)
      .FirstOrDefaultAsync(b => b.Id == id, ct);
  }
}