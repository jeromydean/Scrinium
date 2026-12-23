using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>Reads, writes and locks bundles; a bundle's tokens come from its ACL rows.</summary>
public sealed class BundleRepository : IBundleRepository
{
  // Holds the row until the transaction ends; a second writer waits here instead of racing for a position.
  private const string LockSql = """
    SELECT "Id" AS "Value" FROM "Bundles" WHERE "Id" = @id FOR UPDATE
    """;

  private readonly ScriniumDbContext _context;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
  public BundleRepository(ScriniumDbContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    _context = context;
  }

  /// <inheritdoc />
  public async Task<Bundle?> GetByIdAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);

    Bundle? bundle = await _context.Bundles.SingleOrDefaultAsync(b => b.Id == id, ct);
    if (bundle is not null)
    {
      bundle.SetAccess(await _context.Acls
        .AsNoTracking()
        .Where(a => a.ResourceId == id)
        .Select(a => new AccessEntry(a.PrincipalToken, a.Level, a.Source, a.SourceRuleId, a.SourceTagId))
        .ToListAsync(ct));
      bundle.SetTags(await _context.BundleTags.AsNoTracking().Where(t => t.BundleId == id).Select(t => t.TagId).ToListAsync(ct));
    }

    return bundle;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Bundle>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);

    if (ids.Count == 0)
    {
      return [];
    }

    List<Identity> idList = ids.Distinct().ToList();
    List<Bundle> bundles = await _context.Bundles.AsNoTracking().Where(b => idList.Contains(b.Id)).ToListAsync(ct);
    if (bundles.Count == 0)
    {
      return [];
    }

    List<Identity> found = bundles.Select(b => b.Id).ToList();
    Dictionary<Identity, List<AccessEntry>> entriesByBundle = (await _context.Acls
        .AsNoTracking()
        .Where(a => found.Contains(a.ResourceId))
        .Select(a => new AclRow(a.ResourceId, new AccessEntry(a.PrincipalToken, a.Level, a.Source, a.SourceRuleId, a.SourceTagId)))
        .ToListAsync(ct))
      .GroupBy(a => a.ResourceId)
      .ToDictionary(g => g.Key, g => g.Select(a => a.Entry).ToList());

    Dictionary<Identity, List<Identity>> tagsByBundle = (await _context.BundleTags
        .AsNoTracking()
        .Where(t => found.Contains(t.BundleId))
        .ToListAsync(ct))
      .GroupBy(t => t.BundleId)
      .ToDictionary(g => g.Key, g => g.Select(t => t.TagId).ToList());

    foreach (Bundle bundle in bundles)
    {
      bundle.SetAccess(entriesByBundle.GetValueOrDefault(bundle.Id) ?? []);
      bundle.SetTags(tagsByBundle.GetValueOrDefault(bundle.Id) ?? []);
    }

    return bundles;
  }

  /// <inheritdoc />
  public async Task AddAsync(Bundle bundle, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    await _context.Bundles.AddAsync(bundle, ct);
    await _context.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task UpdateAsync(Bundle bundle, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    _context.Bundles.Update(bundle);
    await _context.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task DeleteAsync(Bundle bundle, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundle);

    // The database cascades the ACL rows; drop tracked ones too so the context stays consistent.
    Identity id = bundle.Id;
    _context.Acls.RemoveRange(_context.Acls.Local.Where(a => a.ResourceId == id).ToList());
    _context.Bundles.Remove(bundle);
    await _context.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task LockAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);

    bool exists;
    if (_context.Database.IsNpgsql())
    {
      List<Guid> locked = await _context.Database
        .SqlQueryRaw<Guid>(LockSql, new NpgsqlParameter("id", id.Value))
        .ToListAsync(ct);
      exists = locked.Count > 0;
    }
    else
    {
      // SQLite (the tests) serializes writers itself and has no FOR UPDATE.
      exists = await _context.Bundles.AnyAsync(b => b.Id == id, ct);
    }

    if (!exists)
    {
      throw new KeyNotFoundException($"Bundle {id} does not exist.");
    }
  }

  /// <inheritdoc />
  public async Task<long> GetNextPositionAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);

    long? last = await _context.Sheets.Where(s => s.BundleId == id).MaxAsync(s => (long?)s.Position, ct);
    return SheetPositions.Next(last);
  }

  private sealed record AclRow(Identity ResourceId, AccessEntry Entry);
}