using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// The RoleMappings table on PostgreSQL (POC-3 slice 2): its unique pair, its cascades from Principals,
// the repository's queries and the configuration sync. The class shares one database: each test makes its
// own group, and the one sync test runs the sync over every row of the class's database on purpose.
public sealed class RoleMappingRepositoryTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);

  public RoleMappingRepositoryTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task SaveChanges_SameRoleAndPrincipalTwice_IsRefused()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    (Identity role, Identity group, _) = await SeedAsync(database, ct);
    UuidV7IdGenerator ids = new(_time);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.RoleMappings.Add(RoleMapping.Create(ids.NewId(), role, group, RoleMappingSource.Configuration, Now, null));
      await context.SaveChangesAsync(ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.RoleMappings.Add(RoleMapping.Create(ids.NewId(), role, group, RoleMappingSource.Configuration, Now, null));

      await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
    }
  }

  [ContainerFact]
  public async Task AddAsync_ThenQueries_StoresTheMappingWithItsEventAndFindsItsRole()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    (Identity role, Identity group, Identity admin) = await SeedAsync(database, ct);
    RoleMapping? added;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      added = await Repository(context).AddAsync(role, group, admin, ct);
    }

    Assert.NotNull(added);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      RoleMappingRepository repository = Repository(context);
      Assert.Equal([role], await repository.GetRoleIdsAsync([group, admin], ct));
      Assert.Contains(await repository.ListAsync(ct), m => m.Id == added.Id && m.Source == RoleMappingSource.Admin && m.CreatedBy == admin);
      Assert.True(await context.OutboxMessages.AnyAsync(m => m.Type == OutboxMessageTypes.RoleMappingChanged && m.Payload.Contains(added.Id.ToString()), ct));
      Assert.Null(await repository.AddAsync(role, group, admin, ct));
    }
  }

  [ContainerFact]
  public async Task DeleteAsync_AdminMapping_RemovesIt()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    (Identity role, Identity group, Identity admin) = await SeedAsync(database, ct);
    Identity mappingId;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      mappingId = (await Repository(context).AddAsync(role, group, admin, ct) ?? throw new InvalidOperationException("Not added.")).Id;
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      RoleMappingRepository repository = Repository(context);
      await repository.DeleteAsync(await repository.FindAsync(mappingId, ct) ?? throw new InvalidOperationException("Not found."), ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.False(await context.RoleMappings.AnyAsync(m => m.Id == mappingId, ct));
    }
  }

  [ContainerFact]
  public async Task DeletingThePrincipal_CascadesToItsMappings()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    (Identity role, Identity group, Identity admin) = await SeedAsync(database, ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await Repository(context).AddAsync(role, group, admin, ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.Principals.Where(p => p.Id == group).ExecuteDeleteAsync(ct);

      Assert.False(await context.RoleMappings.AnyAsync(m => m.PrincipalId == group, ct));
    }
  }

  [ContainerFact]
  public async Task SyncConfigurationAsync_AddsTakesOverAndRemoves()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    (Identity role, Identity group, Identity admin) = await SeedAsync(database, ct);
    (_, Identity otherGroup, _) = await SeedAsync(database, ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await Repository(context).AddAsync(role, group, admin, ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      await Repository(context).SyncConfigurationAsync([(role, group), (role, otherGroup)], ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<RoleMapping> mine = await context.RoleMappings.AsNoTracking().Where(m => m.PrincipalId == group || m.PrincipalId == otherGroup).ToListAsync(ct);
      Assert.Equal(2, mine.Count);
      Assert.All(mine, m => Assert.Equal((RoleMappingSource.Configuration, (Identity?)null), (m.Source, m.CreatedBy)));
      await Repository(context).SyncConfigurationAsync([(role, otherGroup)], ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.False(await context.RoleMappings.AnyAsync(m => m.PrincipalId == group, ct));
      Assert.True(await context.RoleMappings.AnyAsync(m => m.PrincipalId == otherGroup && m.Source == RoleMappingSource.Configuration, ct));
    }
  }

  private RoleMappingRepository Repository(ScriniumDbContext context) => new(context, new UuidV7IdGenerator(_time), TestActors.PersonOrigin, _time);

  // A role (shared by key within the database), a fresh group and the admin who maps roles to it.
  private async Task<(Identity Role, Identity Group, Identity Admin)> SeedAsync(PostgresTestDatabase database, CancellationToken ct)
  {
    string issuer = "https://idp-" + Guid.NewGuid().ToString("N") + ".example.test/realms/scrinium";
    await using (ScriniumDbContext context = database.CreateContext())
    {
      PrincipalRepository principals = new(context, new UuidV7IdGenerator(_time), _time);
      Identity role = (await principals.ResolveRoleAsync(DefaultRoles.Contributor.Key, DefaultRoles.Contributor.DisplayName, ct)).Id;
      Identity group = (await principals.ResolveGroupAsync(issuer, "group", "Group", ct)).Id;
      Identity admin = (await principals.ResolveUserAsync(issuer, "admin", "Admin", null, ct)).Id;
      return (role, group, admin);
    }
  }
}