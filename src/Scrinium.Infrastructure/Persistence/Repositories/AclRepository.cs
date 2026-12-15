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

public class AclRepository : IAclRepository
{
  private readonly ScriniumDbContext _context;

  public AclRepository(ScriniumDbContext context)
  {
    _context = context;
  }

  public async Task<IEnumerable<string>> GetTokensForResourceAsync(Identity resourceId, CancellationToken ct = default)
  {
    return await _context.Acls
      .Where(a => a.ResourceId == resourceId)
      .Select(a => a.PrincipalToken)
      .ToListAsync(ct);
  }
}
