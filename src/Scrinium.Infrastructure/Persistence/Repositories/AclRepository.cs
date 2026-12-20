using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

public sealed class AclRepository : IAclRepository
{
  private readonly ScriniumDbContext _context;
  private readonly IIdGenerator _idGenerator;

  public AclRepository(ScriniumDbContext context, IIdGenerator idGenerator)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(idGenerator);
    _context = context;
    _idGenerator = idGenerator;
  }

  public async Task<IEnumerable<string>> GetTokensForResourceAsync(Identity resourceId, CancellationToken ct = default)
  {
    return await _context.Acls
      .Where(a => a.ResourceId == resourceId)
      .Select(a => a.PrincipalToken)
      .ToListAsync(ct);
  }

  public async Task AddAsync(Identity resourceId, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(resourceId);
    ArgumentNullException.ThrowIfNull(tokens);

    foreach (string token in tokens.Distinct(StringComparer.Ordinal))
    {
      await _context.Acls.AddAsync(new Acl(_idGenerator.NewId(), resourceId, token), ct);
    }

    await _context.SaveChangesAsync(ct);
  }

  public async Task RemoveAllAsync(Identity resourceId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(resourceId);

    List<Acl> entries = await _context.Acls.Where(a => a.ResourceId == resourceId).ToListAsync(ct);
    _context.Acls.RemoveRange(entries);
    await _context.SaveChangesAsync(ct);
  }
}