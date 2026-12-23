using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Access;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Containers.Tests;

// SEC-1 on PostgreSQL: the Acls table's levels, sources and filtered unique indexes (rows per source, POC-5b), the level index query and the
// bundle access service (with its row lock) storing the change and its outbox events. Each test makes its
// own principals and bundles in the class's shared database.
public sealed class BundleAccessTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);

  public BundleAccessTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task SaveChanges_SameBundleAndTokenTwice_IsRefused()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    People people = await SeedPeopleAsync(database, ct);
    Identity bundle = await AddBundleAsync(database, [Manage(people.Owner)], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle, PrincipalTokens.ForUser(people.Owner), AccessLevel.Read, AclSource.Person, Now, null));

      await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
    }
  }

  [ContainerFact]
  public async Task SaveChanges_RowsPerSource_FollowBothFilteredUniqueIndexes()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    People people = await SeedPeopleAsync(database, ct);
    Identity bundle = await AddBundleAsync(database, [Manage(people.Owner), Read(people.Staff)], ct);
    string staff = PrincipalTokens.ForGroup(people.Staff);
    Identity tag = Identity.FromGuid(Guid.NewGuid());
    Identity grant = Identity.FromGuid(Guid.NewGuid());
    Identity otherGrant = Identity.FromGuid(Guid.NewGuid());

    // Beside the group's direct row: a grant row, a second tag's grant row and a hand-off row of the first grant.
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Acls.Add(TagRow(bundle, new AccessEntry(staff, AccessLevel.Write, AclSource.TagGrant, grant, tag)));
      context.Acls.Add(TagRow(bundle, new AccessEntry(staff, AccessLevel.Read, AclSource.TagGrant, otherGrant, tag)));
      context.Acls.Add(TagRow(bundle, new AccessEntry(staff, AccessLevel.Read, AclSource.TagHandOff, grant, tag)));
      await context.SaveChangesAsync(ct);
    }

    // The same grant row twice is refused.
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.Acls.Add(TagRow(bundle, new AccessEntry(staff, AccessLevel.Read, AclSource.TagGrant, grant, tag)));

      await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.Equal(4, await context.Acls.CountAsync(a => a.ResourceId == bundle && a.PrincipalToken == staff, ct));
    }
  }

  [ContainerFact]
  public async Task AddAsync_ThenGetEntriesAndHoldsManage_RoundTripsLevelsAndSources()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    People people = await SeedPeopleAsync(database, ct);
    Identity bundle = await AddBundleAsync(database, [Manage(people.Owner), Read(people.Staff), new AccessEntry(PrincipalTokens.ForUser(people.Other), AccessLevel.Delete, AclSource.Person)], ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      AclRepository acls = new(context, new UuidV7IdGenerator(_time));
      IReadOnlyList<AccessEntry> entries = (await acls.GetEntriesAsync(bundle, ct)).Select(a => a.ToEntry()).ToList();

      Assert.Equal(
        [(AccessLevel.Manage, AclSource.UploadDefault), (AccessLevel.Read, AclSource.UploadDefault), (AccessLevel.Delete, AclSource.Person)],
        new[] { PrincipalTokens.ForUser(people.Owner), PrincipalTokens.ForGroup(people.Staff), PrincipalTokens.ForUser(people.Other) }
          .Select(t => entries.Single(e => e.Token == t)).Select(e => (e.Level, e.Source)));
      Assert.True(await acls.HoldsManageAnywhereAsync([PrincipalTokens.ForUser(people.Owner)], ct));
      Assert.False(await acls.HoldsManageAnywhereAsync([PrincipalTokens.ForUser(people.Other), PrincipalTokens.ForGroup(people.Staff)], ct));
    }
  }

  [ContainerFact]
  public async Task ReplaceAsync_ManagerRemovesTheGroupAndAddsAPerson_StoresTheListAndBothEventsWithTheActor()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    People people = await SeedPeopleAsync(database, ct);
    Identity bundle = await AddBundleAsync(database, [Manage(people.Owner), Read(people.Staff)], ct);
    string owner = PrincipalTokens.ForUser(people.Owner);
    string other = PrincipalTokens.ForUser(people.Other);
    string staff = PrincipalTokens.ForGroup(people.Staff);

    BundleAccessResult result;
    await using (ScriniumDbContext context = database.CreateContext())
    {
      result = await Service(context).ReplaceAsync(
        bundle, new AccessCaller(people.Owner, [owner], false), [new(owner, AccessLevel.Manage), new(other, AccessLevel.Read)], [staff], [], ct);
    }

    Assert.Equal(BundleAccessStatus.Ok, result.Status);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<Acl> stored = await context.Acls.AsNoTracking().Where(a => a.ResourceId == bundle).ToListAsync(ct);
      // Both ids come from the same fake instant, so their order is random: compare both sides sorted.
      Assert.Equal(new[] { other, owner }.Order(StringComparer.Ordinal), stored.Select(a => a.PrincipalToken).Order(StringComparer.Ordinal));
      Acl added = stored.Single(a => a.PrincipalToken == other);
      Assert.Equal((AccessLevel.Read, AclSource.Person, (Identity?)people.Owner), (added.Level, added.Source, added.CreatedBy));
      string bundleText = bundle.ToString();
      List<OutboxMessage> messages = await context.OutboxMessages.AsNoTracking().Where(m => m.Payload.Contains(bundleText)).ToListAsync(ct);
      Assert.Contains(messages, m => m.Type == OutboxMessageTypes.BundleIndexed);
      Assert.Contains(messages, m => m.Type == OutboxMessageTypes.BundleAccessChanged);
      // AUDIT-0: who, from where and when survive the round trip through PostgreSQL.
      Assert.All(messages, m => TestActors.AssertRecorded(TestActors.Person, Now, m));
    }
  }

  [ContainerFact]
  public async Task ReplaceAsync_TwoManagersEachKeepingOnlyTheOther_RunOneAfterTheOther()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    People people = await SeedPeopleAsync(database, ct);
    string owner = PrincipalTokens.ForUser(people.Owner);
    string other = PrincipalTokens.ForUser(people.Other);
    Identity bundle = await AddBundleAsync(database, [Manage(people.Owner), new AccessEntry(other, AccessLevel.Manage, AclSource.Person)], ct);

    async Task<BundleAccessStatus> EditAsync(Identity caller, string keep)
    {
      await using (ScriniumDbContext context = database.CreateContext())
      {
        return (await Service(context).ReplaceAsync(bundle, new AccessCaller(caller, [PrincipalTokens.ForUser(caller)], false), [new(keep, AccessLevel.Manage)], [], [], ct)).Status;
      }
    }

    // Each edit keeps only the other person's entry. The bundle's row lock makes the second wait for the
    // first and read its result, so the bundle ends with exactly one Manage entry, never none or a clash.
    BundleAccessStatus[] statuses = await Task.WhenAll(EditAsync(people.Owner, other), EditAsync(people.Other, owner));

    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<Acl> stored = await context.Acls.AsNoTracking().Where(a => a.ResourceId == bundle).ToListAsync(ct);
      Assert.Single(stored);
      Assert.Equal(AccessLevel.Manage, stored[0].Level);
    }

    Assert.Equal([BundleAccessStatus.Ok, BundleAccessStatus.Ok], statuses);
  }

  private BundleAccessService Service(ScriniumDbContext context)
  {
    UuidV7IdGenerator ids = new(_time);
    return new BundleAccessService(
      context, new BundleRepository(context), new AclRepository(context, ids), new PrincipalRepository(context, ids, _time), new OutboxRepository(context, ids, _time), ids, TestActors.PersonOrigin, _time);
  }

  private static Acl TagRow(Identity bundle, AccessEntry entry) => new(Identity.FromGuid(Guid.NewGuid()), bundle, entry, Now, null);

  private static AccessEntry Manage(Identity user) => new(PrincipalTokens.ForUser(user), AccessLevel.Manage, AclSource.UploadDefault);

  private static AccessEntry Read(Identity group) => new(PrincipalTokens.ForGroup(group), AccessLevel.Read, AclSource.UploadDefault);

  private async Task<People> SeedPeopleAsync(PostgresTestDatabase database, CancellationToken ct)
  {
    string issuer = "https://idp-" + Guid.NewGuid().ToString("N") + ".example.test/realms/scrinium";
    await using (ScriniumDbContext context = database.CreateContext())
    {
      PrincipalRepository principals = new(context, new UuidV7IdGenerator(_time), _time);
      Identity owner = (await principals.ResolveUserAsync(issuer, "owner", "Owner", null, ct)).Id;
      Identity other = (await principals.ResolveUserAsync(issuer, "other", "Other", null, ct)).Id;
      Identity staff = (await principals.ResolveGroupAsync(issuer, "staff", "Staff", ct)).Id;
      return new People(owner, other, staff);
    }
  }

  private async Task<Identity> AddBundleAsync(PostgresTestDatabase database, IReadOnlyList<AccessEntry> entries, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      long number = await new PostgresDocumentNumberAllocator(context).NextAsync(ct);
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, Now, TestPrincipals.Alice);
      context.Bundles.Add(bundle);
      await context.SaveChangesAsync(ct);
      await new AclRepository(context, new UuidV7IdGenerator(_time)).AddAsync(bundle.Id, entries, Now, null, ct);
      return bundle.Id;
    }
  }

  private sealed record People(Identity Owner, Identity Other, Identity Staff);
}