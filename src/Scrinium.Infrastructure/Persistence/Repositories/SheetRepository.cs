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
  private readonly IAclRepository _aclRepository;

  public SheetRepository(ScriniumDbContext context, IAclRepository aclRepository)
  {
    _context = context;
    _aclRepository = aclRepository;
  }

  public async Task<Sheet?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    Sheet? sheet = await _context.Sheets.SingleOrDefaultAsync(s => s.Id == id, ct);
    if (sheet != null)
    {
      IEnumerable<string> tokens = await _aclRepository.GetTokensForResourceAsync(id, ct);
      sheet.SetAllowedAccessTokens(tokens);
    }
    return sheet;
  }

  public async Task<IEnumerable<Sheet>> GetAllAsync(CancellationToken ct = default)
  {
    IEnumerable<Sheet> sheets = await _context.Sheets.ToListAsync(ct);
    foreach (Sheet sheet in sheets)
    {
      IEnumerable<string> tokens = await _aclRepository.GetTokensForResourceAsync(sheet.Id, ct);
      sheet.SetAllowedAccessTokens(tokens);
    }
    return sheets;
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
    IEnumerable<Sheet> sheets = await _context.Sheets
      .Where(s => s.BundleId == bundleId)
      .OrderBy(s => s.SequenceNumber)
      .ToListAsync(ct);

    foreach (Sheet sheet in sheets)
    {
      IEnumerable<string> tokens = await _aclRepository.GetTokensForResourceAsync(sheet.Id, ct);
      sheet.SetAllowedAccessTokens(tokens);
    }

    return sheets;
  }
}