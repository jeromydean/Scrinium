using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>EF Core implementation of <see cref="IDocumentTypeRepository"/>.</summary>
public sealed class DocumentTypeRepository : ListDefinitionRepository<DocumentType>, IDocumentTypeRepository
{
  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DocumentTypeRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, IRequestOrigin origin, TimeProvider timeProvider)
    : base(dbContext, idGenerator, origin, timeProvider)
  {
  }

  /// <inheritdoc />
  protected override DbSet<DocumentType> Entries => DbContext.DocumentTypes;

  /// <inheritdoc />
  protected override string EventType => OutboxMessageTypes.DocumentTypeDefinitionChanged;

  /// <inheritdoc />
  public override async Task<IReadOnlyList<DocumentType>> GetManyAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);
    if (ids.Count == 0)
    {
      return [];
    }

    List<Identity> wanted = ids.Distinct().ToList();
    List<DocumentType> types = await DbContext.DocumentTypes.AsNoTracking().Where(t => wanted.Contains(t.Id)).ToListAsync(ct);
    await LoadDetailsAsync(types, ct);
    return types;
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
      .Where(b => b.DocumentTypeId != null && wanted.Contains(b.DocumentTypeId))
      .GroupBy(b => b.DocumentTypeId)
      .Select(g => new UseCount(g.Key, g.Count()))
      .ToListAsync(ct);
    Dictionary<Identity, int> result = [];
    foreach (UseCount count in counts)
    {
      if (count.TypeId is { } typeId)
      {
        result[typeId] = count.Count;
      }
    }

    return result;
  }

  /// <inheritdoc />
  protected override object Snapshot(DocumentType entry) => new DocumentTypeValues(entry.Name, entry.Description, entry.IsArchived, entry.StatusIds.Select(s => s.Value).ToList());

  /// <inheritdoc />
  protected override async Task LoadDetailsAsync(IReadOnlyCollection<DocumentType> entries, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(entries);
    if (entries.Count == 0)
    {
      return;
    }

    List<Identity> ids = entries.Select(e => e.Id).ToList();
    ILookup<Identity, DocumentTypeStatus> rows = (await DbContext.DocumentTypeStatuses.AsNoTracking().Where(s => ids.Contains(s.DocumentTypeId)).ToListAsync(ct))
      .ToLookup(s => s.DocumentTypeId);
    foreach (DocumentType entry in entries)
    {
      entry.SetStatuses(rows[entry.Id].OrderBy(s => s.Position).Select(s => s.StatusId));
    }
  }

  /// <inheritdoc />
  protected override async Task StageDetailsAsync(DocumentType entry, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(entry);
    Dictionary<Identity, DocumentTypeStatus> rows = await DbContext.DocumentTypeStatuses.Where(s => s.DocumentTypeId == entry.Id).ToDictionaryAsync(s => s.StatusId, ct);
    DbContext.DocumentTypeStatuses.RemoveRange(rows.Values.Where(r => !entry.StatusIds.Contains(r.StatusId)));
    for (int position = 0; position < entry.StatusIds.Count; position++)
    {
      Identity statusId = entry.StatusIds[position];
      if (rows.TryGetValue(statusId, out DocumentTypeStatus? row))
      {
        row.MoveTo(position);
      }
      else
      {
        await DbContext.DocumentTypeStatuses.AddAsync(DocumentTypeStatus.Create(entry.Id, statusId, position), ct);
      }
    }
  }

  /// <inheritdoc />
  protected override Task<bool> NameTakenAsync(string nameKey, Identity id, CancellationToken ct) =>
    DbContext.DocumentTypes.AsNoTracking().AnyAsync(t => t.NameKey == nameKey && t.Id != id, ct);

  private sealed record UseCount(Identity? TypeId, int Count);
}