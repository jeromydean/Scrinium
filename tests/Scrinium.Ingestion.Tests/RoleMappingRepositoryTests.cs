using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

public sealed class RoleMappingRepositoryTests : IDisposable
{
  private const string Issuer = "https://idp.example.test/realms/scrinium";

  private static readonly DateTimeOffset Start = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly PrincipalRepository _principals;
  private readonly RoleMappingRepository _repository;

  public RoleMappingRepositoryTests()
  {
    _principals = new PrincipalRepository(_database.Context, _ids, _time);
    _repository = new RoleMappingRepository(_database.Context, _ids, TestActors.PersonOrigin, _time);
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task AddAsync_NewPair_StoresAnAdminMappingAndAnOutboxEventTogether()
  {
    (Identity contributor, _, Identity group, Identity admin) = await SeedAsync();

    RoleMapping? added = await _repository.AddAsync(contributor, group, admin, TestContext.Current.CancellationToken);

    Assert.NotNull(added);
    RoleMapping stored = await _database.Context.RoleMappings.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((contributor, group, RoleMappingSource.Admin, Start, (Identity?)admin), (stored.RoleId, stored.PrincipalId, stored.Source, stored.CreatedAt, stored.CreatedBy));
    OutboxMessage message = await _database.Context.OutboxMessages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(OutboxMessageTypes.RoleMappingChanged, message.Type);
    TestActors.AssertRecorded(TestActors.Person, Start, message);
  }

  [Fact]
  public async Task AddAsync_PairAlreadyMapped_ReturnsNullAndAddsNothing()
  {
    (Identity contributor, _, Identity group, Identity admin) = await SeedAsync();
    await _repository.AddAsync(contributor, group, admin, TestContext.Current.CancellationToken);

    RoleMapping? again = await _repository.AddAsync(contributor, group, admin, TestContext.Current.CancellationToken);

    Assert.Null(again);
    Assert.Equal(1, await _database.Context.RoleMappings.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(1, await _database.Context.OutboxMessages.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DeleteAsync_Mapping_RemovesItAndWritesAnOutboxEvent()
  {
    (Identity contributor, _, Identity group, Identity admin) = await SeedAsync();
    RoleMapping added = await _repository.AddAsync(contributor, group, admin, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("Not added.");
    RoleMapping tracked = await _repository.FindAsync(added.Id, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("Not found.");

    await _repository.DeleteAsync(tracked, TestContext.Current.CancellationToken);

    Assert.Equal(0, await _database.Context.RoleMappings.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(2, await _database.Context.OutboxMessages.CountAsync(m => m.Type == OutboxMessageTypes.RoleMappingChanged, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ListAsync_SeveralMappings_ReturnsThemOldestFirst()
  {
    (Identity contributor, Identity systemAdmin, Identity group, Identity admin) = await SeedAsync();
    RoleMapping? first = await _repository.AddAsync(systemAdmin, group, admin, TestContext.Current.CancellationToken);
    _time.Advance(TimeSpan.FromMinutes(1));
    RoleMapping? second = await _repository.AddAsync(contributor, group, admin, TestContext.Current.CancellationToken);

    IReadOnlyList<RoleMapping> all = await _repository.ListAsync(TestContext.Current.CancellationToken);

    Assert.Equal([first?.Id, second?.Id], all.Select(m => (Identity?)m.Id));
  }

  [Fact]
  public async Task ListAsync_NoMappings_ReturnsEmpty()
  {
    Assert.Empty(await _repository.ListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task FindAsync_UnknownId_ReturnsNull()
  {
    Assert.Null(await _repository.FindAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetRoleIdsAsync_SeveralPrincipals_ReturnsEachMappedRoleOnce()
  {
    (Identity contributor, Identity systemAdmin, Identity group, Identity admin) = await SeedAsync();
    Identity otherGroup = (await _principals.ResolveGroupAsync(Issuer, "group-2", null, TestContext.Current.CancellationToken)).Id;
    Identity unmapped = (await _principals.ResolveGroupAsync(Issuer, "group-3", null, TestContext.Current.CancellationToken)).Id;
    await _repository.AddAsync(contributor, group, admin, TestContext.Current.CancellationToken);
    await _repository.AddAsync(contributor, otherGroup, admin, TestContext.Current.CancellationToken);
    await _repository.AddAsync(systemAdmin, otherGroup, admin, TestContext.Current.CancellationToken);

    IReadOnlyList<Identity> roles = await _repository.GetRoleIdsAsync([group, otherGroup, unmapped], TestContext.Current.CancellationToken);

    Assert.Equal(new[] { contributor, systemAdmin }.OrderBy(i => i.Value), roles.OrderBy(i => i.Value));
  }

  [Fact]
  public async Task GetRoleIdsAsync_NoPrincipals_ReturnsEmpty()
  {
    Assert.Empty(await _repository.GetRoleIdsAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task SyncConfigurationAsync_FirstRun_AddsEachPairAsConfiguration()
  {
    (Identity contributor, Identity systemAdmin, Identity group, _) = await SeedAsync();

    int changed = await _repository.SyncConfigurationAsync([(contributor, group), (systemAdmin, group)], TestContext.Current.CancellationToken);

    Assert.Equal(2, changed);
    List<RoleMapping> stored = await _database.Context.RoleMappings.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(stored, m => Assert.Equal((RoleMappingSource.Configuration, (Identity?)null), (m.Source, m.CreatedBy)));
    Assert.Equal(new[] { contributor, systemAdmin }.OrderBy(i => i.Value), stored.Select(m => m.RoleId).OrderBy(i => i.Value));
  }

  [Fact]
  public async Task SyncConfigurationAsync_SameConfigurationAgain_ChangesNothing()
  {
    (Identity contributor, _, Identity group, _) = await SeedAsync();
    await _repository.SyncConfigurationAsync([(contributor, group)], TestContext.Current.CancellationToken);

    int changed = await _repository.SyncConfigurationAsync([(contributor, group)], TestContext.Current.CancellationToken);

    Assert.Equal(0, changed);
    Assert.Equal(1, await _database.Context.RoleMappings.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task SyncConfigurationAsync_PairNoLongerConfigured_RemovesItButKeepsAdminMappings()
  {
    (Identity contributor, Identity systemAdmin, Identity group, Identity admin) = await SeedAsync();
    await _repository.SyncConfigurationAsync([(contributor, group)], TestContext.Current.CancellationToken);
    await _repository.AddAsync(systemAdmin, group, admin, TestContext.Current.CancellationToken);

    int changed = await _repository.SyncConfigurationAsync([], TestContext.Current.CancellationToken);

    Assert.Equal(1, changed);
    RoleMapping kept = await _database.Context.RoleMappings.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((systemAdmin, RoleMappingSource.Admin), (kept.RoleId, kept.Source));
  }

  [Fact]
  public async Task SyncConfigurationAsync_AdminPairNowConfigured_BecomesAConfigurationMapping()
  {
    (Identity contributor, _, Identity group, Identity admin) = await SeedAsync();
    await _repository.AddAsync(contributor, group, admin, TestContext.Current.CancellationToken);

    int changed = await _repository.SyncConfigurationAsync([(contributor, group)], TestContext.Current.CancellationToken);

    Assert.Equal(1, changed);
    RoleMapping stored = await _database.Context.RoleMappings.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((contributor, group, RoleMappingSource.Configuration, (Identity?)null), (stored.RoleId, stored.PrincipalId, stored.Source, stored.CreatedBy));
  }

  // Two role principals, a group and the admin who maps roles to it.
  private async Task<(Identity Contributor, Identity SystemAdmin, Identity Group, Identity Admin)> SeedAsync()
  {
    Identity contributor = (await _principals.ResolveRoleAsync(DefaultRoles.Contributor.Key, DefaultRoles.Contributor.DisplayName, TestContext.Current.CancellationToken)).Id;
    Identity systemAdmin = (await _principals.ResolveRoleAsync(DefaultRoles.SystemAdministrator.Key, DefaultRoles.SystemAdministrator.DisplayName, TestContext.Current.CancellationToken)).Id;
    Identity group = (await _principals.ResolveGroupAsync(Issuer, "group-1", "Group one", TestContext.Current.CancellationToken)).Id;
    Identity admin = (await _principals.ResolveUserAsync(Issuer, "admin-sub", "Admin", null, TestContext.Current.CancellationToken)).Id;
    return (contributor, systemAdmin, group, admin);
  }
}