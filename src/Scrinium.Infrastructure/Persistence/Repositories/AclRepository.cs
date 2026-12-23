using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>EF Core implementation of <see cref="IAclRepository"/>.</summary>
public sealed class AclRepository : IAclRepository
{
  private readonly ScriniumDbContext _context;
  private readonly IIdGenerator _idGenerator;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public AclRepository(ScriniumDbContext context, IIdGenerator idGenerator)
  {
    ArgumentNullException.ThrowIfNull(context);
    ArgumentNullException.ThrowIfNull(idGenerator);
    _context = context;
    _idGenerator = idGenerator;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Acl>> GetEntriesAsync(Identity resourceId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(resourceId);

    // A handful of rows; ordered here because SQLite can't order by a DateTimeOffset.
    List<Acl> entries = await _context.Acls.Where(a => a.ResourceId == resourceId).ToListAsync(ct);
    return entries.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id.Value).ToList();
  }

  /// <inheritdoc />
  public async Task AddAsync(Identity resourceId, IEnumerable<AccessEntry> entries, DateTimeOffset at, Identity? createdBy, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(resourceId);
    ArgumentNullException.ThrowIfNull(entries);

    HashSet<RowKey> seen = [];
    foreach (AccessEntry entry in entries)
    {
      if (seen.Add(RowKey.Of(entry)))
      {
        await _context.Acls.AddAsync(new Acl(_idGenerator.NewId(), resourceId, entry, at, createdBy), ct);
      }
    }

    await _context.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task<bool> ReplaceAsync(Identity resourceId, IReadOnlyList<AccessEntry> entries, DateTimeOffset at, Identity? changedBy, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(resourceId);
    ArgumentNullException.ThrowIfNull(entries);

    Dictionary<RowKey, AccessEntry> wanted = [];
    foreach (AccessEntry entry in entries)
    {
      wanted.TryAdd(RowKey.Of(entry), entry);
    }

    bool changed = false;
    List<Acl> current = await _context.Acls.Where(a => a.ResourceId == resourceId).ToListAsync(ct);
    foreach (Acl row in current)
    {
      if (!wanted.Remove(RowKey.Of(row.ToEntry()), out AccessEntry? entry))
      {
        _context.Acls.Remove(row);
        changed = true;
      }
      else if (entry.Level != row.Level || entry.Source != row.Source)
      {
        row.Change(entry.Level, entry.Source, at, changedBy);
        changed = true;
      }
    }

    foreach (AccessEntry entry in wanted.Values)
    {
      await _context.Acls.AddAsync(new Acl(_idGenerator.NewId(), resourceId, entry, at, changedBy), ct);
      changed = true;
    }

    await _context.SaveChangesAsync(ct);
    return changed;
  }

  // A row's identity under the two unique indexes: a direct row by token; a tag row by token, source and grant.
  private readonly record struct RowKey(string Token, AclSource? Source, Identity? RuleId)
  {
    public static RowKey Of(AccessEntry entry) =>
      entry.IsDirect ? new RowKey(entry.Token, null, null) : new RowKey(entry.Token, entry.Source, entry.RuleId);
  }

  /// <inheritdoc />
  public async Task<bool> HoldsManageAnywhereAsync(IReadOnlyCollection<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    if (tokens.Count == 0)
    {
      return false;
    }

    List<string> list = tokens.Distinct(StringComparer.Ordinal).ToList();
    return await _context.Acls.AnyAsync(a => a.Level == AccessLevel.Manage && list.Contains(a.PrincipalToken), ct);
  }
}