using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>EF Core implementation of <see cref="ITagRepository"/>.</summary>
public sealed class TagRepository : ListDefinitionRepository<Tag>, ITagRepository
{
  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public TagRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, IRequestOrigin origin, TimeProvider timeProvider)
    : base(dbContext, idGenerator, origin, timeProvider)
  {
  }

  /// <inheritdoc />
  protected override DbSet<Tag> Entries => DbContext.Tags;

  /// <inheritdoc />
  protected override string EventType => OutboxMessageTypes.TagDefinitionChanged;

  /// <inheritdoc />
  public override async Task<IReadOnlyList<Tag>> GetManyAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);
    if (ids.Count == 0)
    {
      return [];
    }

    List<Identity> wanted = ids.Distinct().ToList();
    return await DbContext.Tags.AsNoTracking().Where(t => wanted.Contains(t.Id)).ToListAsync(ct);
  }

  /// <inheritdoc />
  public override async Task<IReadOnlyDictionary<Identity, int>> CountUsesAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);
    if (ids.Count == 0)
    {
      return new Dictionary<Identity, int>();
    }

    List<Identity> wanted = ids.Distinct().ToList();
    return await DbContext.BundleTags.AsNoTracking()
      .Where(t => wanted.Contains(t.TagId))
      .GroupBy(t => t.TagId)
      .Select(g => new { TagId = g.Key, Count = g.Count() })
      .ToDictionaryAsync(g => g.TagId, g => g.Count, ct);
  }

  /// <inheritdoc />
  protected override object Snapshot(Tag entry) => new TagValues(entry.Name, TagRules.ColorName(entry.Color), entry.Description, entry.IsArchived);

  /// <inheritdoc />
  protected override Task<bool> NameTakenAsync(string nameKey, Identity id, CancellationToken ct) =>
    DbContext.Tags.AsNoTracking().AnyAsync(t => t.NameKey == nameKey && t.Id != id, ct);
}