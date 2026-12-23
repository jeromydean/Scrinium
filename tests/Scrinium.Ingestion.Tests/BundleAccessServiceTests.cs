using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Access;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Ingestion.Tests;

// SEC-1: reading and changing a bundle's ACL over a real (SQLite) database.
public sealed class BundleAccessServiceTests : IDisposable
{
  private const string Issuer = "https://idp.example.test/realms/scrinium";

  private static readonly DateTimeOffset Start = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly FakeTimeProvider _time = new(Start);
  private readonly AclRepository _acls;
  private readonly PrincipalRepository _principals;
  private readonly BundleAccessService _service;
  private long _lastNumber;

  public BundleAccessServiceTests()
  {
    _acls = new AclRepository(Db, _ids);
    _principals = new PrincipalRepository(Db, _ids, _time);
    _service = new BundleAccessService(Db, new BundleRepository(Db), _acls, _principals, new OutboxRepository(Db, _ids, _time), _ids, TestActors.PersonOrigin, _time);
  }

  private ScriniumDbContext Db => _database.Context;

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task GetAsync_CallerWithManage_ReturnsTheEntries()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner), Read(people.Staff));

    BundleAccessResult result = await _service.GetAsync(bundle, Caller(people.Owner), TestContext.Current.CancellationToken);

    Assert.Equal(BundleAccessStatus.Ok, result.Status);
    Assert.Equal([PrincipalTokens.ForUser(people.Owner), PrincipalTokens.ForGroup(people.Staff)], result.Entries.Select(e => e.PrincipalToken));
  }

  [Theory]
  [InlineData(AccessLevel.Read)]
  [InlineData(AccessLevel.Write)]
  [InlineData(AccessLevel.Delete)]
  public async Task GetAsync_CallerBelowManage_IsForbidden(AccessLevel level)
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner), new AccessEntry(PrincipalTokens.ForUser(people.Other), level, AclSource.Person));

    BundleAccessResult result = await _service.GetAsync(bundle, Caller(people.Other), TestContext.Current.CancellationToken);

    Assert.Equal((BundleAccessStatus.Forbidden, 0), (result.Status, result.Entries.Count));
  }

  [Fact]
  public async Task GetAsync_CallerWithoutAnEntry_IsNotFound()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner));

    Assert.Equal(BundleAccessStatus.NotFound, (await _service.GetAsync(bundle, Caller(people.Other), TestContext.Current.CancellationToken)).Status);
  }

  [Fact]
  public async Task GetAsync_UnknownBundle_IsNotFound()
  {
    People people = await SeedPeopleAsync();

    Assert.Equal(BundleAccessStatus.NotFound, (await _service.GetAsync(Identity.FromGuid(Guid.NewGuid()), Caller(people.Owner, manageAny: true), TestContext.Current.CancellationToken)).Status);
  }

  [Fact]
  public async Task GetAsync_ManageAnyWithoutAnEntry_ReturnsTheEntries()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Read(people.Staff));

    BundleAccessResult result = await _service.GetAsync(bundle, Caller(people.Other, manageAny: true), TestContext.Current.CancellationToken);

    Assert.Equal((BundleAccessStatus.Ok, 1), (result.Status, result.Entries.Count));
  }

  [Fact]
  public async Task ReplaceAsync_Change_CommitsTheEntriesWithBundleIndexedAndBundleAccessChanged()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner), Read(people.Staff));
    _time.Advance(TimeSpan.FromMinutes(5));

    BundleAccessResult result = await _service.ReplaceAsync(
      bundle,
      Caller(people.Owner),
      [Set(PrincipalTokens.ForUser(people.Owner), AccessLevel.Manage), Set(PrincipalTokens.ForUser(people.Other), AccessLevel.Write)],
      [],
      [],
      TestContext.Current.CancellationToken);

    Assert.Equal(BundleAccessStatus.Ok, result.Status);
    Db.ChangeTracker.Clear();
    Dictionary<string, Acl> rows = await Db.Acls.Where(a => a.ResourceId == bundle).ToDictionaryAsync(a => a.PrincipalToken, TestContext.Current.CancellationToken);
    Assert.Equal(3, rows.Count);
    Acl other = rows[PrincipalTokens.ForUser(people.Other)];
    Assert.Equal((AccessLevel.Write, AclSource.Person, Start.AddMinutes(5), (Identity?)people.Owner), (other.Level, other.Source, other.CreatedAt, other.CreatedBy));
    Assert.Equal(AclSource.UploadDefault, rows[PrincipalTokens.ForGroup(people.Staff)].Source);
    List<OutboxMessage> messages = await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      new[] { OutboxMessageTypes.BundleAccessChanged, OutboxMessageTypes.BundleIndexed }.Order(StringComparer.Ordinal),
      messages.Select(m => m.Type).Order(StringComparer.Ordinal));
    Assert.All(messages, m => Assert.Equal(OutboxPayload.ForEntity(bundle), m.Payload));
    Assert.All(messages, m => TestActors.AssertRecorded(TestActors.Person, Start.AddMinutes(5), m));
  }

  [Fact]
  public async Task ReplaceAsync_NothingChanges_SendsNoEvent()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner));

    BundleAccessResult result = await _service.ReplaceAsync(bundle, Caller(people.Owner), [Set(PrincipalTokens.ForUser(people.Owner), AccessLevel.Manage)], [], [], TestContext.Current.CancellationToken);

    Assert.Equal(BundleAccessStatus.Ok, result.Status);
    Assert.Empty(await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReplaceAsync_RemovingTheLastManage_IsRefusedAndChangesNothing()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner), Read(people.Staff));

    BundleAccessResult result = await _service.ReplaceAsync(bundle, Caller(people.Owner), [], [PrincipalTokens.ForUser(people.Owner)], [], TestContext.Current.CancellationToken);

    Assert.Equal((BundleAccessStatus.Refused, (AclEditError?)AclEditError.LastManage), (result.Status, result.EditError));
    Db.ChangeTracker.Clear();
    Assert.Equal(2, await Db.Acls.CountAsync(a => a.ResourceId == bundle, TestContext.Current.CancellationToken));
    Assert.Empty(await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReplaceAsync_UnlistedOtherSourceEntry_IsKept()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner), Read(people.Staff));

    await _service.ReplaceAsync(bundle, Caller(people.Owner), [Set(PrincipalTokens.ForUser(people.Owner), AccessLevel.Manage)], [], [], TestContext.Current.CancellationToken);

    Db.ChangeTracker.Clear();
    Assert.True(await Db.Acls.AnyAsync(a => a.ResourceId == bundle && a.PrincipalToken == PrincipalTokens.ForGroup(people.Staff), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReplaceAsync_CallerBelowManage_IsForbiddenAndChangesNothing()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner), new AccessEntry(PrincipalTokens.ForUser(people.Other), AccessLevel.Write, AclSource.Person));

    BundleAccessResult result = await _service.ReplaceAsync(bundle, Caller(people.Other), [Set(PrincipalTokens.ForUser(people.Other), AccessLevel.Manage)], [], [], TestContext.Current.CancellationToken);

    Assert.Equal(BundleAccessStatus.Forbidden, result.Status);
    Db.ChangeTracker.Clear();
    Assert.Equal(AccessLevel.Write, (await Db.Acls.SingleAsync(a => a.PrincipalToken == PrincipalTokens.ForUser(people.Other), TestContext.Current.CancellationToken)).Level);
  }

  [Fact]
  public async Task ReplaceAsync_ManageAnyOnABundleWithoutManage_RepairsIt()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Read(people.Staff));

    BundleAccessResult result = await _service.ReplaceAsync(bundle, Caller(people.Other, manageAny: true), [Set(PrincipalTokens.ForUser(people.Owner), AccessLevel.Manage)], [], [], TestContext.Current.CancellationToken);

    Assert.Equal(BundleAccessStatus.Ok, result.Status);
    Assert.Contains(result.Entries, e => e.PrincipalToken == PrincipalTokens.ForUser(people.Owner) && e.Level == AccessLevel.Manage);
  }

  [Fact]
  public async Task ReplaceAsync_PrincipalThatDoesNotExist_IsUnknown()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner));

    BundleAccessResult result = await _service.ReplaceAsync(bundle, Caller(people.Owner), [Set(PrincipalTokens.ForUser(people.Owner), AccessLevel.Manage), Set(PrincipalTokens.ForUser(Identity.FromGuid(Guid.NewGuid())), AccessLevel.Read)], [], [], TestContext.Current.CancellationToken);

    Assert.Equal(BundleAccessStatus.UnknownPrincipal, result.Status);
  }

  [Fact]
  public async Task ReplaceAsync_RoleToken_IsUnknown()
  {
    People people = await SeedPeopleAsync();
    Identity bundle = await AddBundleAsync(Manage(people.Owner));
    Identity role = (await _principals.ResolveRoleAsync(DefaultRoles.Contributor.Key, DefaultRoles.Contributor.DisplayName, TestContext.Current.CancellationToken)).Id;

    BundleAccessResult result = await _service.ReplaceAsync(bundle, Caller(people.Owner), [Set(PrincipalTokens.ForUser(people.Owner), AccessLevel.Manage), Set(PrincipalTokens.ForRole(role), AccessLevel.Read)], [], [], TestContext.Current.CancellationToken);

    Assert.Equal(BundleAccessStatus.UnknownPrincipal, result.Status);
  }

  [Fact]
  public async Task ReplaceAsync_UnknownBundle_IsNotFound()
  {
    People people = await SeedPeopleAsync();

    BundleAccessResult result = await _service.ReplaceAsync(Identity.FromGuid(Guid.NewGuid()), Caller(people.Owner, manageAny: true), [], [], [], TestContext.Current.CancellationToken);

    Assert.Equal(BundleAccessStatus.NotFound, result.Status);
  }

  private static AccessCaller Caller(Identity user, bool manageAny = false) => new(user, [PrincipalTokens.ForUser(user)], manageAny);

  private static AccessEntry Manage(Identity user) => new(PrincipalTokens.ForUser(user), AccessLevel.Manage, AclSource.UploadDefault);

  private static AccessEntry Read(Identity group) => new(PrincipalTokens.ForGroup(group), AccessLevel.Read, AclSource.UploadDefault);

  private static AclEditRequestEntry Set(string token, AccessLevel level) => new(token, level);

  private async Task<People> SeedPeopleAsync()
  {
    Identity owner = (await _principals.ResolveUserAsync(Issuer, "owner", "Owner", null, TestContext.Current.CancellationToken)).Id;
    Identity other = (await _principals.ResolveUserAsync(Issuer, "other", "Other", null, TestContext.Current.CancellationToken)).Id;
    Identity staff = (await _principals.ResolveGroupAsync(Issuer, "staff", "Staff", TestContext.Current.CancellationToken)).Id;
    return new People(owner, other, staff);
  }

  private async Task<Identity> AddBundleAsync(params AccessEntry[] entries)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, Start, TestPrincipals.Alice);
    Db.Bundles.Add(bundle);
    await Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    await _acls.AddAsync(bundle.Id, entries, Start, null, TestContext.Current.CancellationToken);
    Db.ChangeTracker.Clear();
    return bundle.Id;
  }

  private sealed record People(Identity Owner, Identity Other, Identity Staff);
}