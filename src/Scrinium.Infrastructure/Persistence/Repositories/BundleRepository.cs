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
  private readonly IAclRepository _aclRepository;

  public BundleRepository(ScriniumDbContext context, IAclRepository aclRepository)
  {
    _context = context;
    _aclRepository = aclRepository;
  }

  public async Task<Bundle?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    Bundle? bundle = await _context.Bundles.SingleOrDefaultAsync(b => b.Id == id, ct);
    if (bundle != null)
    {
      IEnumerable<string> tokens = await _aclRepository.GetTokensForResourceAsync(id, ct);
      bundle.SetAllowedAccessTokens(tokens);
    }
    return bundle;
  }

  public async Task<IEnumerable<Bundle>> GetAllAsync(CancellationToken ct = default)
  {
    IEnumerable<Bundle> bundles = await _context.Bundles.ToListAsync(ct);
    foreach (Bundle bundle in bundles)
    {
      IEnumerable<string> tokens = await _aclRepository.GetTokensForResourceAsync(bundle.Id, ct);
      bundle.SetAllowedAccessTokens(tokens);
    }
    return bundles;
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
    Bundle? bundle = await _context.Bundles
      .Include(b => b.Sheets)
      .FirstOrDefaultAsync(b => b.Id == id, ct);

    if (bundle != null)
    {
      IEnumerable<string> tokens = await _aclRepository.GetTokensForResourceAsync(id, ct);
      bundle.SetAllowedAccessTokens(tokens);

      foreach (Sheet sheet in bundle.Sheets)
      {
        IEnumerable<string> sheetTokens = await _aclRepository.GetTokensForResourceAsync(sheet.Id, ct);
        sheet.SetAllowedAccessTokens(sheetTokens);
      }
    }

    return bundle;
  }
}