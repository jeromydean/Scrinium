using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>EF Core implementation of <see cref="IStatusRepository"/>.</summary>
public sealed class StatusRepository : ListDefinitionRepository<Status>, IStatusRepository
{
  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public StatusRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, IRequestOrigin origin, TimeProvider timeProvider)
    : base(dbContext, idGenerator, origin, timeProvider)
  {
  }

  /// <inheritdoc />
  protected override DbSet<Status> Entries => DbContext.Statuses;

  /// <inheritdoc />
  protected override string EventType => OutboxMessageTypes.StatusDefinitionChanged;

  /// <inheritdoc />
  public override async Task<IReadOnlyList<Status>> GetManyAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);
    if (ids.Count == 0)
    {
      return [];
    }

    List<Identity> wanted = ids.Distinct().ToList();
    return await DbContext.Statuses.AsNoTracking().Where(s => wanted.Contains(s.Id)).ToListAsync(ct);
  }

  /// <inheritdoc />
  public override async Task<IReadOnlyDictionary<Identity, int>> CountUsesAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);
    if (ids.Count == 0)
    {
      return new Dictionary<Identity, int>();
    }

    List<Identity?> wanted = ids.Distinct().Cast<Identity?>().ToList();
    List<UseCount> counts = await DbContext.Bundles.AsNoTracking()
      .Where(b => b.StatusId != null && wanted.Contains(b.StatusId))
      .GroupBy(b => b.StatusId)
      .Select(g => new UseCount(g.Key, g.Count()))
      .ToListAsync(ct);
    Dictionary<Identity, int> result = [];
    foreach (UseCount count in counts)
    {
      if (count.StatusId is { } statusId)
      {
        result[statusId] = count.Count;
      }
    }

    return result;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyDictionary<Identity, int>> CountTypesAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);
    if (ids.Count == 0)
    {
      return new Dictionary<Identity, int>();
    }

    List<Identity> wanted = ids.Distinct().ToList();
    return await DbContext.DocumentTypeStatuses.AsNoTracking()
      .Where(s => wanted.Contains(s.StatusId))
      .GroupBy(s => s.StatusId)
      .Select(g => new { StatusId = g.Key, Count = g.Count() })
      .ToDictionaryAsync(g => g.StatusId, g => g.Count, ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Status>> ListForTypeAsync(Identity? documentTypeId, CancellationToken ct = default)
  {
    if (documentTypeId is null)
    {
      return [];
    }

    List<DocumentTypeStatus> rows = await DbContext.DocumentTypeStatuses.AsNoTracking()
      .Where(s => s.DocumentTypeId == documentTypeId)
      .OrderBy(s => s.Position)
      .ToListAsync(ct);
    Dictionary<Identity, Status> statuses = (await GetManyAsync(rows.Select(r => r.StatusId).ToList(), ct)).ToDictionary(s => s.Id);
    return rows.Select(r => statuses.GetValueOrDefault(r.StatusId)).OfType<Status>().ToList();
  }

  /// <inheritdoc />
  protected override async Task<bool> IsInUseAsync(Identity id, CancellationToken ct) =>
    await base.IsInUseAsync(id, ct) || (await CountTypesAsync([id], ct)).ContainsKey(id);

  /// <inheritdoc />
  protected override object Snapshot(Status entry) => new StatusValues(entry.Name, StatusRules.CategoryName(entry.Category), entry.Description, entry.IsArchived);

  /// <inheritdoc />
  protected override Task<bool> NameTakenAsync(string nameKey, Identity id, CancellationToken ct) =>
    DbContext.Statuses.AsNoTracking().AnyAsync(s => s.NameKey == nameKey && s.Id != id, ct);

  private sealed record UseCount(Identity? StatusId, int Count);
}