using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// PrincipalRepository on PostgreSQL: the unique key with NULLS NOT DISTINCT (roles have no issuer), two
// requests creating the same principal at once, the membership replacement's transaction and ILIKE.
// The class shares one database: each test uses its own issuer or role key.
public sealed class PrincipalRepositoryTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
  private static readonly PrincipalKind[] People = [PrincipalKind.User];

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);

  public PrincipalRepositoryTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task SaveChanges_SameRoleKeyTwice_IsRefusedAlthoughTheIssuerIsNull()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string key = "role-" + Guid.NewGuid().ToString("N");
    UuidV7IdGenerator ids = new(_time);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Principals.Add(Principal.Create(ids.NewId(), PrincipalKind.Role, null, key, "Role", null, Now));
      await context.SaveChangesAsync(ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Principals.Add(Principal.Create(ids.NewId(), PrincipalKind.Role, null, key, "Role", null, Now));

      await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
    }
  }

  [ContainerFact]
  public async Task SaveChanges_SameSubjectAsUserAndGroup_IsAllowed()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string issuer = NewIssuer();
    UuidV7IdGenerator ids = new(_time);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Principals.Add(Principal.Create(ids.NewId(), PrincipalKind.User, issuer, "same", null, null, Now));
      context.Principals.Add(Principal.Create(ids.NewId(), PrincipalKind.Group, issuer, "same", null, null, Now));

      Assert.Equal(2, await context.SaveChangesAsync(ct));
    }
  }

  [ContainerFact]
  public async Task ResolveUserAsync_TwoRequestsAtOnce_BothGetTheSamePrincipal()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string issuer = NewIssuer();
    await using (ScriniumDbContext contextA = database.CreateContext())
    await using (ScriniumDbContext contextB = database.CreateContext())
    {
      Principal[] resolved = await Task.WhenAll(
        Repository(contextA).ResolveUserAsync(issuer, "sub-1", "Ada", null, ct),
        Repository(contextB).ResolveUserAsync(issuer, "sub-1", "Ada", null, ct));

      Assert.Equal(resolved[0].Id, resolved[1].Id);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.Equal(1, await context.Principals.CountAsync(p => p.Issuer == issuer, ct));
    }
  }

  [ContainerFact]
  public async Task ReplaceMembershipsAsync_NewList_ReplacesTheOldOne()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string issuer = NewIssuer();
    IReadOnlyList<Principal> latest;
    Principal user;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      PrincipalRepository repository = Repository(context);
      user = await repository.ResolveUserAsync(issuer, "sub-1", null, null, ct);
      await repository.ReplaceMembershipsAsync(user.Id, issuer, MembershipSource.Keycloak, [new ExternalGroup("g1", "one"), new ExternalGroup("g2", "two")], ct);
      latest = await repository.ReplaceMembershipsAsync(user.Id, issuer, MembershipSource.Keycloak, [new ExternalGroup("g2", "two"), new ExternalGroup("g3", "three")], ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<Membership> rows = await context.Memberships.AsNoTracking().Where(m => m.PrincipalId == user.Id).ToListAsync(ct);
      Assert.Equal(latest.Select(g => g.Id.Value).Order(), rows.Select(m => m.GroupId.Value).Order());
      Assert.All(rows, m => Assert.Equal(MembershipSource.Keycloak, m.Source));
    }
  }

  [ContainerFact]
  public async Task ReplaceMembershipsAsync_TwoRequestsAtOnce_BothSucceedAndLeaveOneSetOfRows()
  {
    // The desktop sends several requests together with each new token; each replaces the memberships.
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string issuer = NewIssuer();
    Principal user;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      user = await Repository(context).ResolveUserAsync(issuer, "sub-1", null, null, ct);
    }

    ExternalGroup[] groups = [new ExternalGroup("g1", null), new ExternalGroup("g2", null)];
    for (int round = 0; round < 5; round++)
    {
      List<ScriniumDbContext> contexts = Enumerable.Range(0, 4).Select(_ => database.CreateContext()).ToList();
      try
      {
        await Task.WhenAll(contexts.Select(c => Repository(c).ReplaceMembershipsAsync(user.Id, issuer, MembershipSource.Keycloak, groups, ct)));
      }
      finally
      {
        foreach (ScriniumDbContext context in contexts)
        {
          await context.DisposeAsync();
        }
      }
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.Equal(2, await context.Memberships.CountAsync(m => m.PrincipalId == user.Id, ct));
    }
  }

  [ContainerFact]
  public async Task SearchAsync_QueryInAnotherCase_FindsNonAsciiNames()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    string issuer = NewIssuer();
    string marker = Guid.NewGuid().ToString("N");
    await using (ScriniumDbContext context = database.CreateContext())
    {
      PrincipalRepository repository = Repository(context);
      await repository.ResolveUserAsync(issuer, "sub-1", "Émile " + marker, null, ct);
      await repository.ResolveUserAsync(issuer, "sub-2", "50% " + marker, null, ct);
      await repository.ResolveUserAsync(issuer, "sub-3", "500 " + marker, null, ct);

      IReadOnlyList<Principal> accented = await repository.SearchAsync("émile " + marker.ToUpperInvariant(), People, 10, ct);
      IReadOnlyList<Principal> percent = await repository.SearchAsync("0% " + marker, People, 10, ct);

      Assert.Equal("sub-1", Assert.Single(accented).ExternalId);
      Assert.Equal("sub-2", Assert.Single(percent).ExternalId);
    }
  }

  private PrincipalRepository Repository(ScriniumDbContext context) => new(context, new UuidV7IdGenerator(_time), _time);

  private static string NewIssuer() => "https://idp.example.test/realms/" + Guid.NewGuid().ToString("N");
}