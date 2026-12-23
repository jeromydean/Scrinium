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
    return await DbContext.DocumentTypes.AsNoTracking().Where(t => wanted.Contains(t.Id)).ToListAsync(ct);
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
  protected override object Snapshot(DocumentType entry) => new DocumentTypeValues(entry.Name, entry.Description, entry.IsArchived);

  /// <inheritdoc />
  protected override Task<bool> NameTakenAsync(string nameKey, Identity id, CancellationToken ct) =>
    DbContext.DocumentTypes.AsNoTracking().AnyAsync(t => t.NameKey == nameKey && t.Id != id, ct);

  private sealed record UseCount(Identity? TypeId, int Count);
}