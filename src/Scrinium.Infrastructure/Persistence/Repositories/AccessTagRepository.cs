using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>EF Core implementation of <see cref="IAccessTagRepository"/>.</summary>
public sealed class AccessTagRepository : IAccessTagRepository
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the repository.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public AccessTagRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, IRequestOrigin origin, TimeProvider timeProvider)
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
  public async Task<IReadOnlyList<AccessTagDefinition>> ListAsync(bool includeArchived, CancellationToken ct = default)
  {
    // A small list, filtered and ordered here (SQLite can't compare the archived DateTimeOffset).
    List<Tag> tags = await _dbContext.Tags.AsNoTracking().Where(t => t.Kind == TagKind.Access).ToListAsync(ct);
    tags = tags.Where(t => includeArchived || !t.IsArchived).OrderBy(t => t.NameKey, StringComparer.Ordinal).ThenBy(t => t.Id.Value).ToList();
    return await WithRulesAsync(tags, ct);
  }

  /// <inheritdoc />
  public async Task<AccessTagDefinition?> GetAsync(Identity tagId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tagId);
    Tag? tag = await _dbContext.Tags.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tagId && t.Kind == TagKind.Access, ct);
    return tag is null ? null : (await WithRulesAsync([tag], ct))[0];
  }

  /// <inheritdoc />
  public async Task<IReadOnlyDictionary<Identity, AccessTagRule>> GetRulesAsync(IReadOnlyCollection<Identity> tagIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tagIds);
    List<Identity> ids = tagIds.Distinct().ToList();
    if (ids.Count == 0)
    {
      return new Dictionary<Identity, AccessTagRule>();
    }

    List<Tag> tags = await _dbContext.Tags.AsNoTracking().Where(t => ids.Contains(t.Id) && t.Kind == TagKind.Access).ToListAsync(ct);
    IReadOnlyList<AccessTagDefinition> definitions = await WithRulesAsync(tags, ct);
    IReadOnlyDictionary<string, string> names = await GroupNamesAsync(definitions, ct);
    return definitions.ToDictionary(d => d.Tag.Id, d => AccessTagRule.From(d, names));
  }

  /// <inheritdoc />
  public async Task<IReadOnlyDictionary<Identity, int>> CountPendingAsync(IReadOnlyCollection<Identity> tagIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tagIds);
    List<Identity> ids = tagIds.Distinct().ToList();
    if (ids.Count == 0)
    {
      return new Dictionary<Identity, int>();
    }

    // A bundle carrying the tag is pending when a current grant has no matching row on it, or when one of the tag's
    // grant rows matches no current grant (deleted, or at another level).
    List<PendingCount> counts = await _dbContext.BundleTags.AsNoTracking()
      .Where(bt => ids.Contains(bt.TagId))
      .Where(bt =>
        _dbContext.AccessTagGrants.Any(g => g.TagId == bt.TagId
          && !_dbContext.Acls.Any(a => a.ResourceId == bt.BundleId && a.Source == AclSource.TagGrant && a.SourceRuleId == g.Id && a.Level == g.Level && a.PrincipalToken == g.GroupToken))
        || _dbContext.Acls.Any(a => a.ResourceId == bt.BundleId && a.Source == AclSource.TagGrant && a.SourceTagId == bt.TagId
          && !_dbContext.AccessTagGrants.Any(g => g.Id == a.SourceRuleId && g.Level == a.Level)))
      .GroupBy(bt => bt.TagId)
      .Select(g => new PendingCount(g.Key, g.Count()))
      .ToListAsync(ct);
    return counts.ToDictionary(c => c.TagId, c => c.Count);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Identity>> ListBundlesCarryingAsync(Identity tagId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tagId);
    List<Identity> ids = await _dbContext.BundleTags.AsNoTracking().Where(bt => bt.TagId == tagId).Select(bt => bt.BundleId).ToListAsync(ct);
    return ids.OrderBy(id => id.Value).ToList();
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Identity>> ListRemovableByAsync(IReadOnlyCollection<string> tokens, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    List<string> list = tokens.Distinct(StringComparer.Ordinal).ToList();
    if (list.Count == 0)
    {
      return [];
    }

    List<Identity> ids = await _dbContext.AccessTagDelegations.AsNoTracking()
      .Where(d => d.Right == AccessTagRight.Remove && list.Contains(d.GroupToken))
      .Select(d => d.TagId)
      .Distinct()
      .ToListAsync(ct);
    return ids.OrderBy(id => id.Value).ToList();
  }

  /// <inheritdoc />
  public async Task<ListSaveStatus> AddAsync(Tag tag, IReadOnlyList<AccessTagGrantSpec> grants, AccessTagDelegation delegation, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tag);
    ArgumentNullException.ThrowIfNull(grants);
    ArgumentNullException.ThrowIfNull(delegation);
    if (!tag.IsAccess)
    {
      throw new ArgumentException("Only Access tags have grants.", nameof(tag));
    }

    Validate(grants, delegation);
    if (await _dbContext.Tags.AsNoTracking().AnyAsync(t => t.NameKey == tag.NameKey, ct))
    {
      return ListSaveStatus.DuplicateName;
    }

    DateTimeOffset now = _timeProvider.GetUtcNow();
    List<AccessTagGrant> newGrants = grants.Select(g => AccessTagGrant.Create(_idGenerator.NewId(), tag.Id, g.GroupToken, g.Level, g.KeepReadAfterHandOff, now, tag.CreatedBy)).ToList();
    List<AccessTagDelegationEntry> newDelegates = DelegatesOf(tag.Id, delegation);
    await _dbContext.Tags.AddAsync(tag, ct);
    await _dbContext.AccessTagGrants.AddRangeAsync(newGrants, ct);
    await _dbContext.AccessTagDelegations.AddRangeAsync(newDelegates, ct);

    string created = OutboxPayload.For(new ListDefinitionChange(tag.Id.Value, nameof(ListChangeAction.Created), null, new TagValues(tag.Name, TagRules.ColorName(tag.Color), tag.Description, tag.IsArchived)));
    await AddEventAsync(OutboxMessageTypes.TagDefinitionChanged, created, now, ct);
    await AddEventAsync(OutboxMessageTypes.AccessTagRuleChanged, OutboxPayload.For(Change(tag.Id, [], [], newGrants, newDelegates)), now, ct);
    try
    {
      await _dbContext.SaveChangesAsync(ct);
      return ListSaveStatus.Saved;
    }
    catch (DbUpdateException)
    {
      // Someone took the name first (the unique key on the name).
      _dbContext.ChangeTracker.Clear();
      return ListSaveStatus.DuplicateName;
    }
  }

  /// <inheritdoc />
  public async Task<(ListSaveStatus Status, AccessTagDefinition? Tag)> ReplaceGrantsAsync(Identity tagId, IReadOnlyList<AccessTagGrantSpec> grants, Identity by, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tagId);
    ArgumentNullException.ThrowIfNull(grants);
    ArgumentNullException.ThrowIfNull(by);
    if (AccessTagRules.ValidateGrants(grants) is { } error)
    {
      throw new ArgumentException(error, nameof(grants));
    }

    if (!await IsAccessTagAsync(tagId, ct))
    {
      return (ListSaveStatus.NotFound, null);
    }

    List<AccessTagGrant> current = await _dbContext.AccessTagGrants.Where(g => g.TagId == tagId).ToListAsync(ct);
    List<AccessTagDelegationEntry> delegates = await _dbContext.AccessTagDelegations.AsNoTracking().Where(d => d.TagId == tagId).ToListAsync(ct);
    List<AccessTagGrantValues> before = ValuesOf(current);
    DateTimeOffset now = _timeProvider.GetUtcNow();
    Dictionary<string, AccessTagGrantSpec> wanted = grants.ToDictionary(g => g.GroupToken, StringComparer.Ordinal);
    bool changed = false;
    foreach (AccessTagGrant grant in current)
    {
      if (wanted.Remove(grant.GroupToken, out AccessTagGrantSpec? spec))
      {
        changed |= grant.Change(spec.Level, spec.KeepReadAfterHandOff, now, by);
      }
      else
      {
        _dbContext.AccessTagGrants.Remove(grant);
        changed = true;
      }
    }

    foreach (AccessTagGrantSpec spec in wanted.Values)
    {
      await _dbContext.AccessTagGrants.AddAsync(AccessTagGrant.Create(_idGenerator.NewId(), tagId, spec.GroupToken, spec.Level, spec.KeepReadAfterHandOff, now, by), ct);
      changed = true;
    }

    if (!changed)
    {
      _dbContext.ChangeTracker.Clear();
      return (ListSaveStatus.Unchanged, await GetAsync(tagId, ct));
    }

    List<AccessTagGrant> after = _dbContext.ChangeTracker.Entries<AccessTagGrant>()
      .Where(e => e.State != EntityState.Deleted && e.Entity.TagId == tagId)
      .Select(e => e.Entity)
      .ToList();
    AccessTagRuleChange change = new(tagId.Value, before, ValuesOf(after), Adders(delegates), Adders(delegates), Removers(delegates), Removers(delegates));
    await AddEventAsync(OutboxMessageTypes.AccessTagRuleChanged, OutboxPayload.For(change), now, ct);
    await _dbContext.SaveChangesAsync(ct);
    _dbContext.ChangeTracker.Clear();
    return (ListSaveStatus.Saved, await GetAsync(tagId, ct));
  }

  /// <inheritdoc />
  public async Task<(ListSaveStatus Status, AccessTagDefinition? Tag)> ReplaceDelegationAsync(Identity tagId, AccessTagDelegation delegation, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tagId);
    ArgumentNullException.ThrowIfNull(delegation);
    if (AccessTagRules.ValidateDelegation(delegation) is { } error)
    {
      throw new ArgumentException(error, nameof(delegation));
    }

    if (!await IsAccessTagAsync(tagId, ct))
    {
      return (ListSaveStatus.NotFound, null);
    }

    List<AccessTagDelegationEntry> current = await _dbContext.AccessTagDelegations.Where(d => d.TagId == tagId).ToListAsync(ct);
    List<AccessTagDelegationEntry> wanted = DelegatesOf(tagId, delegation);
    if (KeysOf(current).SetEquals(KeysOf(wanted)))
    {
      _dbContext.ChangeTracker.Clear();
      return (ListSaveStatus.Unchanged, await GetAsync(tagId, ct));
    }

    List<AccessTagGrantValues> grants = ValuesOf(await _dbContext.AccessTagGrants.AsNoTracking().Where(g => g.TagId == tagId).ToListAsync(ct));
    HashSet<(string, AccessTagRight)> keep = KeysOf(wanted);
    HashSet<(string, AccessTagRight)> have = KeysOf(current);
    _dbContext.AccessTagDelegations.RemoveRange(current.Where(d => !keep.Contains((d.GroupToken, d.Right))));
    await _dbContext.AccessTagDelegations.AddRangeAsync(wanted.Where(d => !have.Contains((d.GroupToken, d.Right))), ct);
    AccessTagRuleChange change = new(tagId.Value, grants, grants, Adders(current), Adders(wanted), Removers(current), Removers(wanted));
    await AddEventAsync(OutboxMessageTypes.AccessTagRuleChanged, OutboxPayload.For(change), _timeProvider.GetUtcNow(), ct);
    await _dbContext.SaveChangesAsync(ct);
    _dbContext.ChangeTracker.Clear();
    return (ListSaveStatus.Saved, await GetAsync(tagId, ct));
  }

  private static void Validate(IReadOnlyList<AccessTagGrantSpec> grants, AccessTagDelegation delegation)
  {
    if ((AccessTagRules.ValidateGrants(grants) ?? AccessTagRules.ValidateDelegation(delegation)) is { } error)
    {
      throw new ArgumentException(error, nameof(grants));
    }
  }

  private static List<AccessTagDelegationEntry> DelegatesOf(Identity tagId, AccessTagDelegation delegation) =>
    delegation.Add.Distinct(StringComparer.Ordinal).Select(g => AccessTagDelegationEntry.Create(tagId, g, AccessTagRight.Add))
      .Concat(delegation.Remove.Distinct(StringComparer.Ordinal).Select(g => AccessTagDelegationEntry.Create(tagId, g, AccessTagRight.Remove)))
      .ToList();

  private static HashSet<(string, AccessTagRight)> KeysOf(IEnumerable<AccessTagDelegationEntry> delegates) => [.. delegates.Select(d => (d.GroupToken, d.Right))];

  private static List<string> Adders(IEnumerable<AccessTagDelegationEntry> delegates) =>
    delegates.Where(d => d.Right == AccessTagRight.Add).Select(d => d.GroupToken).Order(StringComparer.Ordinal).ToList();

  private static List<string> Removers(IEnumerable<AccessTagDelegationEntry> delegates) =>
    delegates.Where(d => d.Right == AccessTagRight.Remove).Select(d => d.GroupToken).Order(StringComparer.Ordinal).ToList();

  private static List<AccessTagGrantValues> ValuesOf(IEnumerable<AccessTagGrant> grants) =>
    grants.OrderBy(g => g.GroupToken, StringComparer.Ordinal)
      .Select(g => new AccessTagGrantValues(g.Id.Value, g.GroupToken, g.Level == AccessLevel.Write ? "write" : "read", g.KeepReadAfterHandOff, g.Version))
      .ToList();

  private static AccessTagRuleChange Change(Identity tagId, IReadOnlyList<AccessTagGrant> oldGrants, IReadOnlyList<AccessTagDelegationEntry> oldDelegates, IReadOnlyList<AccessTagGrant> newGrants, IReadOnlyList<AccessTagDelegationEntry> newDelegates) =>
    new(tagId.Value, ValuesOf(oldGrants), ValuesOf(newGrants), Adders(oldDelegates), Adders(newDelegates), Removers(oldDelegates), Removers(newDelegates));

  private Task<bool> IsAccessTagAsync(Identity tagId, CancellationToken ct) =>
    _dbContext.Tags.AsNoTracking().AnyAsync(t => t.Id == tagId && t.Kind == TagKind.Access, ct);

  private async Task<IReadOnlyList<AccessTagDefinition>> WithRulesAsync(List<Tag> tags, CancellationToken ct)
  {
    if (tags.Count == 0)
    {
      return [];
    }

    List<Identity> ids = tags.Select(t => t.Id).ToList();
    ILookup<Identity, AccessTagGrant> grants = (await _dbContext.AccessTagGrants.AsNoTracking().Where(g => ids.Contains(g.TagId)).ToListAsync(ct)).ToLookup(g => g.TagId);
    ILookup<Identity, AccessTagDelegationEntry> delegates = (await _dbContext.AccessTagDelegations.AsNoTracking().Where(d => ids.Contains(d.TagId)).ToListAsync(ct)).ToLookup(d => d.TagId);
    return tags.Select(t => new AccessTagDefinition(
        t,
        grants[t.Id].OrderBy(g => g.GroupToken, StringComparer.Ordinal).ToList(),
        delegates[t.Id].OrderBy(d => d.Right).ThenBy(d => d.GroupToken, StringComparer.Ordinal).ToList()))
      .ToList();
  }

  // Display names of the groups the tags name, by token; a group without a name shows its external id.
  private async Task<IReadOnlyDictionary<string, string>> GroupNamesAsync(IEnumerable<AccessTagDefinition> definitions, CancellationToken ct)
  {
    List<Identity> ids = [];
    foreach (string token in definitions.SelectMany(d => d.Grants.Select(g => g.GroupToken).Concat(d.Delegates.Select(e => e.GroupToken))).Distinct(StringComparer.Ordinal))
    {
      if (PrincipalTokens.TryParse(token, out PrincipalKind kind, out Identity id) && kind == PrincipalKind.Group)
      {
        ids.Add(id);
      }
    }

    if (ids.Count == 0)
    {
      return new Dictionary<string, string>();
    }

    List<Principal> found = await _dbContext.Principals.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
    return found.ToDictionary(
      p => PrincipalTokens.ForGroup(p.Id),
      p => string.IsNullOrWhiteSpace(p.DisplayName) ? p.ExternalId : p.DisplayName,
      StringComparer.Ordinal);
  }

  private sealed record PendingCount(Identity TagId, int Count);

  private async Task AddEventAsync(string type, string payload, DateTimeOffset now, CancellationToken ct) =>
    await _dbContext.OutboxMessages.AddAsync(new OutboxMessage(_idGenerator.NewId(), type, payload, now.UtcDateTime, await _origin.GetActorAsync(ct), now), ct);
}