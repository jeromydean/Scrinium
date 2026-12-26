using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// The EF Core work shared by the tag, document type and status lists (POC-5, WORK-1): every change and its definition event go
/// in one save; names are unique ignoring case (checked first, and by the unique index for races).
/// </summary>
/// <typeparam name="T">The entry type.</typeparam>
public abstract class ListDefinitionRepository<T> : IListDefinitionRepository<T>
  where T : class, IListDefinition
{
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  protected ListDefinitionRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, IRequestOrigin origin, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    DbContext = dbContext;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
  }

  /// <summary>The context.</summary>
  protected ScriniumDbContext DbContext { get; }

  /// <summary>The table.</summary>
  protected abstract DbSet<T> Entries { get; }

  /// <summary>The outbox type of the definition events.</summary>
  protected abstract string EventType { get; }

  /// <inheritdoc />
  public async Task<IReadOnlyList<T>> ListAsync(bool includeArchived, CancellationToken ct = default)
  {
    // Small lists, filtered and ordered here (SQLite can't compare the archived DateTimeOffset).
    List<T> all = await Entries.AsNoTracking().ToListAsync(ct);
    await LoadDetailsAsync(all, ct);
    return all.Where(e => includeArchived || !e.IsArchived).OrderBy(e => e.NameKey, StringComparer.Ordinal).ThenBy(e => e.Id.Value).ToList();
  }

  /// <inheritdoc />
  public async Task<T?> GetAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);
    return (await GetManyAsync([id], ct)).SingleOrDefault();
  }

  /// <inheritdoc />
  public abstract Task<IReadOnlyList<T>> GetManyAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <inheritdoc />
  public abstract Task<IReadOnlyDictionary<Identity, int>> CountUsesAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default);

  /// <inheritdoc />
  public async Task<ListSaveStatus> AddAsync(T entry, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(entry);
    if (await NameTakenAsync(entry.NameKey, entry.Id, ct))
    {
      return ListSaveStatus.DuplicateName;
    }

    await Entries.AddAsync(entry, ct);
    await StageDetailsAsync(entry, ct);
    await AddEventAsync(entry.Id, ListChangeAction.Created, null, Snapshot(entry), ct);
    return await SaveAsync(ListSaveStatus.Saved, ct);
  }

  /// <inheritdoc />
  public async Task<(ListSaveStatus Status, T? Entry)> ChangeAsync(Identity id, ListChangeAction action, Action<T> change, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(change);
    T? entry = await Entries.FindAsync([id], ct);
    if (entry is null)
    {
      return (ListSaveStatus.NotFound, null);
    }

    await LoadDetailsAsync([entry], ct);
    object before = Snapshot(entry);
    try
    {
      change(entry);
    }
    catch (ArgumentException)
    {
      DbContext.ChangeTracker.Clear();
      throw;
    }

    object after = Snapshot(entry);
    if (Equals(before, after))
    {
      DbContext.ChangeTracker.Clear();
      return (ListSaveStatus.Unchanged, entry);
    }

    if (await NameTakenAsync(entry.NameKey, entry.Id, ct))
    {
      DbContext.ChangeTracker.Clear();
      return (ListSaveStatus.DuplicateName, null);
    }

    await StageDetailsAsync(entry, ct);
    await AddEventAsync(entry.Id, action, before, after, ct);
    ListSaveStatus status = await SaveAsync(ListSaveStatus.Saved, ct);
    return (status, status == ListSaveStatus.Saved ? entry : null);
  }

  /// <inheritdoc />
  public async Task<ListSaveStatus> DeleteAsync(Identity id, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(id);
    T? entry = await Entries.FindAsync([id], ct);
    if (entry is null)
    {
      return ListSaveStatus.NotFound;
    }

    if (await IsInUseAsync(id, ct))
    {
      DbContext.ChangeTracker.Clear();
      return ListSaveStatus.InUse;
    }

    await LoadDetailsAsync([entry], ct);
    Entries.Remove(entry);
    await AddEventAsync(entry.Id, ListChangeAction.Deleted, Snapshot(entry), null, ct);

    // A document that took the entry since the count meets the restrict foreign key.
    return await SaveAsync(ListSaveStatus.Saved, ct, ListSaveStatus.InUse);
  }

  /// <summary>Returns the entry's values as its events record them (a record, compared by value).</summary>
  protected abstract object Snapshot(T entry);

  /// <summary>Returns <c>true</c> when an entry other than <paramref name="id"/> has the name key.</summary>
  protected abstract Task<bool> NameTakenAsync(string nameKey, Identity id, CancellationToken ct);

  /// <summary>Whether something uses the entry, so it can't be deleted: by default a document.</summary>
  protected virtual async Task<bool> IsInUseAsync(Identity id, CancellationToken ct) => (await CountUsesAsync([id], ct)).ContainsKey(id);

  /// <summary>Loads what an entry has in other tables; nothing by default.</summary>
  protected virtual Task LoadDetailsAsync(IReadOnlyCollection<T> entries, CancellationToken ct) => Task.CompletedTask;

  /// <summary>Adds the changes to those other tables to the context, to be saved with the entry; nothing by default.</summary>
  protected virtual Task StageDetailsAsync(T entry, CancellationToken ct) => Task.CompletedTask;

  private async Task AddEventAsync(Identity id, ListChangeAction action, object? before, object? after, CancellationToken ct)
  {
    DateTimeOffset now = _timeProvider.GetUtcNow();
    string payload = OutboxPayload.For(new ListDefinitionChange(id.Value, action.ToString(), before, after));
    await DbContext.OutboxMessages.AddAsync(new OutboxMessage(_idGenerator.NewId(), EventType, payload, now.UtcDateTime, await _origin.GetActorAsync(ct), now), ct);
  }

  private async Task<ListSaveStatus> SaveAsync(ListSaveStatus saved, CancellationToken ct, ListSaveStatus onConflict = ListSaveStatus.DuplicateName)
  {
    try
    {
      await DbContext.SaveChangesAsync(ct);
      return saved;
    }
    catch (DbUpdateException)
    {
      // Another Records manager took the name first (unique key), or a document took the entry (restrict key).
      DbContext.ChangeTracker.Clear();
      return onConflict;
    }
  }
}