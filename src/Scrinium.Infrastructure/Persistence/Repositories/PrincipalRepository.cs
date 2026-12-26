using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence.Repositories;

/// <summary>
/// Principals and memberships in EF Core (SEC-3). A first visit can race another request for the same
/// identity: the unique key on (kind, issuer, external id) lets one insert win, and the loser reads the winner's row.
/// </summary>
public sealed class PrincipalRepository : IPrincipalRepository
{
  // Requests that arrive together with a new token replace the same user's memberships: holding the user's
  // principal row until the transaction ends makes the second wait, then delete the first's rows.
  private const string LockUserSql = """
    SELECT "Id" AS "Value" FROM "Principals" WHERE "Id" = @id FOR UPDATE
    """;

  private readonly ScriniumDbContext _dbContext;
  private readonly IIdGenerator _idGenerator;
  private readonly TimeProvider _timeProvider;

  /// <summary>Creates the repository.</summary>
  public PrincipalRepository(ScriniumDbContext dbContext, IIdGenerator idGenerator, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _dbContext = dbContext;
    _idGenerator = idGenerator;
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public Task<Principal> ResolveUserAsync(string issuer, string subject, string? displayName, string? email, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
    ArgumentException.ThrowIfNullOrWhiteSpace(subject);
    return ResolveAsync(PrincipalKind.User, issuer, subject, displayName, email, ct);
  }

  /// <inheritdoc />
  public Task<Principal> ResolveServiceAsync(string? issuer, string clientId, string? displayName, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
    return ResolveAsync(PrincipalKind.Service, issuer, clientId, displayName, null, ct);
  }

  /// <inheritdoc />
  public Task<Principal> ResolveGroupAsync(string issuer, string groupId, string? displayName, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
    ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
    return ResolveAsync(PrincipalKind.Group, issuer, groupId, displayName, null, ct);
  }

  /// <inheritdoc />
  public Task<Principal> ResolveRoleAsync(string key, string displayName, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(key);
    return ResolveAsync(PrincipalKind.Role, null, key, displayName, null, ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Principal>> GetByIdsAsync(IReadOnlyCollection<Identity> ids, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(ids);
    if (ids.Count == 0)
    {
      return [];
    }

    List<Identity> wanted = ids.Distinct().ToList();
    return await _dbContext.Principals.AsNoTracking().Where(p => wanted.Contains(p.Id)).ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Principal>> ReplaceMembershipsAsync(Identity userId, string issuer, MembershipSource source, IReadOnlyCollection<ExternalGroup> groups, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(userId);
    ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
    ArgumentNullException.ThrowIfNull(groups);

    // Groups are resolved first, each in its own short save, so a race on a new group never rolls back
    // the replacement below.
    List<Principal> resolved = [];
    foreach (ExternalGroup group in groups.Where(g => !string.IsNullOrWhiteSpace(g.ExternalId)).DistinctBy(g => g.ExternalId, StringComparer.Ordinal))
    {
      resolved.Add(await ResolveGroupAsync(issuer, group.ExternalId.Trim(), group.DisplayName, ct));
    }

    DateTimeOffset now = _timeProvider.GetUtcNow();
    using (IDbContextTransaction? own = _dbContext.Database.CurrentTransaction is null ? await _dbContext.Database.BeginTransactionAsync(ct) : null)
    {
      if (_dbContext.Database.IsNpgsql())
      {
        // SQLite (the tests) serializes writers itself and has no FOR UPDATE.
        await _dbContext.Database.SqlQueryRaw<Guid>(LockUserSql, new NpgsqlParameter("id", userId.Value)).ToListAsync(ct);
      }

      await _dbContext.Memberships.Where(m => m.PrincipalId == userId).ExecuteDeleteAsync(ct);
      foreach (Principal group in resolved)
      {
        await _dbContext.Memberships.AddAsync(Membership.Create(userId, group.Id, source, now), ct);
      }

      await _dbContext.SaveChangesAsync(ct);
      if (own is not null)
      {
        await own.CommitAsync(ct);
      }
    }

    // The rows were saved through the change tracker; later reads must see the table, not these entities.
    foreach (Membership added in _dbContext.ChangeTracker.Entries<Membership>().Select(e => e.Entity).ToList())
    {
      _dbContext.Entry(added).State = EntityState.Detached;
    }

    return resolved;
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Identity>> GetGroupIdsAsync(Identity userId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(userId);
    return await _dbContext.Memberships.AsNoTracking()
      .Where(m => m.PrincipalId == userId)
      .Select(m => m.GroupId)
      .ToListAsync(ct);
  }

  /// <inheritdoc />
  public async Task<IReadOnlyDictionary<Identity, IReadOnlyList<Identity>>> GetGroupIdsForAsync(IReadOnlyCollection<Identity> userIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(userIds);
    if (userIds.Count == 0)
    {
      return new Dictionary<Identity, IReadOnlyList<Identity>>();
    }

    List<Identity> wanted = userIds.Distinct().ToList();
    return (await _dbContext.Memberships.AsNoTracking().Where(m => wanted.Contains(m.PrincipalId)).ToListAsync(ct))
      .GroupBy(m => m.PrincipalId)
      .ToDictionary(g => g.Key, g => (IReadOnlyList<Identity>)g.Select(m => m.GroupId).ToList());
  }

  /// <inheritdoc />
  public async Task<IReadOnlyList<Principal>> SearchAsync(string? query, IReadOnlyCollection<PrincipalKind> kinds, int limit, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(kinds);
    ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

    List<PrincipalKind> wanted = kinds.Distinct().ToList();
    IQueryable<Principal> principals = _dbContext.Principals.AsNoTracking().Where(p => wanted.Contains(p.Kind));
    if (!string.IsNullOrWhiteSpace(query))
    {
      // Case ignored: ILIKE on PostgreSQL; SQLite's LIKE (the tests) already ignores ASCII case.
      string pattern = "%" + EscapeLike(query.Trim()) + "%";
      principals = _dbContext.Database.IsNpgsql()
        ? principals.Where(p =>
          EF.Functions.ILike(p.DisplayName, pattern, LikeEscape)
          || (p.Email != null && EF.Functions.ILike(p.Email, pattern, LikeEscape))
          || EF.Functions.ILike(p.ExternalId, pattern, LikeEscape))
        : principals.Where(p =>
          EF.Functions.Like(p.DisplayName, pattern, LikeEscape)
          || (p.Email != null && EF.Functions.Like(p.Email, pattern, LikeEscape))
          || EF.Functions.Like(p.ExternalId, pattern, LikeEscape));
    }

    return await principals.OrderBy(p => p.DisplayName).ThenBy(p => p.Id).Take(limit).ToListAsync(ct);
  }

  private const string LikeEscape = "\\";

  // The search text is matched literally: its own wildcards and the escape character are escaped.
  private static string EscapeLike(string text) =>
    text.Replace(LikeEscape, LikeEscape + LikeEscape, StringComparison.Ordinal)
      .Replace("%", LikeEscape + "%", StringComparison.Ordinal)
      .Replace("_", LikeEscape + "_", StringComparison.Ordinal);

  private async Task<Principal> ResolveAsync(PrincipalKind kind, string? issuer, string externalId, string? displayName, string? email, CancellationToken ct)
  {
    DateTimeOffset now = _timeProvider.GetUtcNow();
    Principal? existing = await FindAsync(kind, issuer, externalId, ct);
    if (existing is not null)
    {
      existing.Update(displayName, email, now);
      await _dbContext.SaveChangesAsync(ct);
      return existing;
    }

    Principal created = Principal.Create(_idGenerator.NewId(), kind, issuer, externalId, displayName, email, now);
    await _dbContext.Principals.AddAsync(created, ct);
    try
    {
      await _dbContext.SaveChangesAsync(ct);
      return created;
    }
    catch (DbUpdateException)
    {
      // Another request created the same principal first: use its row.
      _dbContext.Entry(created).State = EntityState.Detached;
      return await FindAsync(kind, issuer, externalId, ct) ?? throw new InvalidOperationException($"Principal {kind} {externalId} could not be created or found.");
    }
  }

  private Task<Principal?> FindAsync(PrincipalKind kind, string? issuer, string externalId, CancellationToken ct) =>
    issuer is null
      ? _dbContext.Principals.SingleOrDefaultAsync(p => p.Kind == kind && p.Issuer == null && p.ExternalId == externalId, ct)
      : _dbContext.Principals.SingleOrDefaultAsync(p => p.Kind == kind && p.Issuer == issuer && p.ExternalId == externalId, ct);
}