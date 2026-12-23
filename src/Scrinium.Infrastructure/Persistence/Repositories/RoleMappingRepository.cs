using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>EF Core implementation of <see cref="IRoleMappingRepository"/>.</summary>
public sealed class RoleMappingRepository : IRoleMappingRepository
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public RoleMappingRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, IRequestOrigin origin, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<RoleMapping>> ListAsync(CancellationToken ct = default)
  {
    // A handful of rows; ordered here because SQLite can't order by a DateTimeOffset.
    List<RoleMapping> all = await _dbContext.RoleMappings.AsNoTracking().ToListAsync(ct);
    return all.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id.Value).ToList();
  }

  /// <inheritdoc />
  public Task<RoleMapping?> FindAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);
    return _dbContext.RoleMappings.SingleOrDefaultAsync(m => m.Id == id, ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Identity>> GetRoleIdsAsync(IReadOnlyCollection<Identity> principalIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(principalIds);
    if (principalIds.Count == 0)
    {
      return [];
    }

    List<Identity> wanted = principalIds.Distinct().ToList();
    return await _dbContext.RoleMappings.AsNoTracking()
      .Where(m => wanted.Contains(m.PrincipalId))
      .Select(m => m.RoleId)
      .Distinct()
      .ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task<RoleMapping?> AddAsync(Identity roleId, Identity principalId, Identity createdBy, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(roleId);
    ArgumentNullException.ThrowIfNull(principalId);
    ArgumentNullException.ThrowIfNull(createdBy);
    if (await _dbContext.RoleMappings.AnyAsync(m => m.RoleId == roleId && m.PrincipalId == principalId, ct))
    {
      return null;
    }

    DateTimeOffset now = _timeProvider.GetUtcNow();
    RoleMapping mapping = RoleMapping.Create(_idGenerator.NewId(), roleId, principalId, RoleMappingSource.Admin, now, createdBy);
    await _dbContext.RoleMappings.AddAsync(mapping, ct);
    await _dbContext.OutboxMessages.AddAsync(await ChangedAsync(mapping.Id, now, ct), ct);
    try
    {
      await _dbContext.SaveChangesAsync(ct);
    }
    catch (DbUpdateException)
    {
      // Another admin added the same mapping first.
      _dbContext.ChangeTracker.Clear();
      return null;
    }

    return mapping;
  }

  /// <inheritdoc />
  public async Task DeleteAsync(RoleMapping mapping, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(mapping);
    _dbContext.RoleMappings.Remove(mapping);
    await _dbContext.OutboxMessages.AddAsync(await ChangedAsync(mapping.Id, _timeProvider.GetUtcNow(), ct), ct);
    await _dbContext.SaveChangesAsync(ct);
  }

  /// <inheritdoc />
  public async Task<int> SyncConfigurationAsync(IReadOnlyCollection<(Identity RoleId, Identity PrincipalId)> mappings, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(mappings);
    HashSet<(Guid RoleId, Guid PrincipalId)> wanted = mappings.Select(m => (m.RoleId.Value, m.PrincipalId.Value)).ToHashSet();
    List<RoleMapping> existing = await _dbContext.RoleMappings.ToListAsync(ct);
    DateTimeOffset now = _timeProvider.GetUtcNow();
    int changed = 0;
    foreach (RoleMapping row in existing)
    {
      bool listed = wanted.Remove((row.RoleId.Value, row.PrincipalId.Value));
      if (row.Source == RoleMappingSource.Configuration && !listed)
      {
        _dbContext.RoleMappings.Remove(row);
        changed++;
      }
      else if (row.Source == RoleMappingSource.Admin && listed)
      {
        // The configuration now owns this pair: it becomes read-only.
        _dbContext.RoleMappings.Remove(row);
        await _dbContext.RoleMappings.AddAsync(RoleMapping.Create(_idGenerator.NewId(), row.RoleId, row.PrincipalId, RoleMappingSource.Configuration, now, null), ct);
        changed++;
      }
    }

    foreach ((Guid roleId, Guid principalId) in wanted)
    {
      await _dbContext.RoleMappings.AddAsync(RoleMapping.Create(_idGenerator.NewId(), new Identity(roleId), new Identity(principalId), RoleMappingSource.Configuration, now, null), ct);
      changed++;
    }

    await _dbContext.SaveChangesAsync(ct);
    return changed;
  }

  private async Task<OutboxMessage> ChangedAsync(Identity mappingId, DateTimeOffset at, CancellationToken ct) =>
    new(_idGenerator.NewId(), OutboxMessageTypes.RoleMappingChanged, OutboxPayload.ForEntity(mappingId), at.UtcDateTime, await _origin.GetActorAsync(ct), at);
}