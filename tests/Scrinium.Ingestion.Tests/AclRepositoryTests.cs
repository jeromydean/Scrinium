using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

public sealed class AclRepositoryTests : IDisposable
{
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset Later = CreatedAt.AddHours(1);

  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly AclRepository _repository;
  private long _lastNumber;

  public AclRepositoryTests()
  {
    _repository = new AclRepository(_database.Context, _ids);
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task AddAsync_TwoEntries_StoresEachWithItsLevelSourceTimeAndCreator()
  {
    Identity resourceId = await AddBundleAsync();

    await _repository.AddAsync(resourceId, [Manage(TestPrincipals.AliceToken), Read(TestPrincipals.StaffToken)], CreatedAt, TestPrincipals.Alice, TestContext.Current.CancellationToken);

    List<Acl> rows = await _database.Context.Acls.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Acl alice = rows.Single(a => a.PrincipalToken == TestPrincipals.AliceToken);
    Acl staff = rows.Single(a => a.PrincipalToken == TestPrincipals.StaffToken);
    Assert.Equal((SequentialIdGenerator.Expected(1), resourceId, AccessLevel.Manage, AclSource.UploadDefault, CreatedAt, (Identity?)TestPrincipals.Alice), (alice.Id, alice.ResourceId, alice.Level, alice.Source, alice.CreatedAt, alice.CreatedBy));
    Assert.Equal((SequentialIdGenerator.Expected(2), AccessLevel.Read, (Identity?)null), (staff.Id, staff.Level, staff.SourceRuleId));
  }

  [Fact]
  public async Task AddAsync_DuplicateToken_KeepsTheFirstAndUsesOneId()
  {
    await _repository.AddAsync(await AddBundleAsync(), [Manage(TestPrincipals.AliceToken), Read(TestPrincipals.AliceToken)], CreatedAt, null, TestContext.Current.CancellationToken);

    Acl row = Assert.Single(await _database.Context.Acls.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
    Assert.Equal((SequentialIdGenerator.Expected(1), AccessLevel.Manage), (row.Id, row.Level));
    Assert.Equal(1, _ids.Count);
  }

  [Fact]
  public async Task AddAsync_NoEntries_UsesNoIds()
  {
    await _repository.AddAsync(await AddBundleAsync(), [], CreatedAt, null, TestContext.Current.CancellationToken);

    Assert.Empty(_database.Context.Acls);
    Assert.Equal(0, _ids.Count);
  }

  [Fact]
  public async Task AddAsync_UnknownBundle_IsRejectedByForeignKey()
  {
    await Assert.ThrowsAsync<DbUpdateException>(() => _repository.AddAsync(Identity.FromGuid(Guid.NewGuid()), [Read(TestPrincipals.AliceToken)], CreatedAt, null, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task SaveChanges_SameTokenTwiceOnABundle_IsRefusedByTheUniqueIndex()
  {
    Identity bundle = await AddBundleAsync();
    await _repository.AddAsync(bundle, [Read(TestPrincipals.AliceToken)], CreatedAt, null, TestContext.Current.CancellationToken);

    _database.Context.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle, TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.Person, CreatedAt, null));

    await Assert.ThrowsAsync<DbUpdateException>(() => _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task SaveChanges_TagRowsBesideADirectRow_AreStored()
  {
    Identity bundle = await AddBundleAsync();
    Identity tag = Identity.FromGuid(Guid.NewGuid());
    Identity grant = Identity.FromGuid(Guid.NewGuid());

    await _repository.AddAsync(
      bundle,
      [Read(TestPrincipals.StaffToken), FromTag(AclSource.TagGrant, AccessLevel.Write, grant, tag), FromTag(AclSource.TagGrant, AccessLevel.Read, Identity.FromGuid(Guid.NewGuid()), tag), FromTag(AclSource.TagHandOff, AccessLevel.Read, grant, tag)],
      CreatedAt,
      null,
      TestContext.Current.CancellationToken);

    List<Acl> rows = await _database.Context.Acls.AsNoTracking().Where(a => a.ResourceId == bundle).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(4, rows.Count);
    Assert.Equal((grant, tag), (rows.Single(r => r.Source == AclSource.TagGrant && r.Level == AccessLevel.Write).SourceRuleId, rows.Single(r => r.Source == AclSource.TagHandOff).SourceTagId));
  }

  [Fact]
  public async Task SaveChanges_SameTagRowTwiceOnABundle_IsRefusedByTheUniqueIndex()
  {
    Identity bundle = await AddBundleAsync();
    Identity tag = Identity.FromGuid(Guid.NewGuid());
    Identity grant = Identity.FromGuid(Guid.NewGuid());
    await _repository.AddAsync(bundle, [FromTag(AclSource.TagGrant, AccessLevel.Write, grant, tag)], CreatedAt, null, TestContext.Current.CancellationToken);

    _database.Context.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle, FromTag(AclSource.TagGrant, AccessLevel.Read, grant, tag), CreatedAt, null));

    await Assert.ThrowsAsync<DbUpdateException>(() => _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReplaceAsync_DirectRowChangedBesideATagRow_LeavesTheTagRow()
  {
    Identity bundle = await AddBundleAsync();
    AccessEntry tagRow = FromTag(AclSource.TagGrant, AccessLevel.Write, Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()));
    await _repository.AddAsync(bundle, [Read(TestPrincipals.StaffToken), tagRow], CreatedAt, null, TestContext.Current.CancellationToken);

    bool changed = await _repository.ReplaceAsync(bundle, [new AccessEntry(TestPrincipals.StaffToken, AccessLevel.Write, AclSource.Person), tagRow], Later, TestPrincipals.Alice, TestContext.Current.CancellationToken);

    Assert.True(changed);
    List<Acl> rows = await _database.Context.Acls.AsNoTracking().Where(a => a.ResourceId == bundle).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      [(AclSource.Person, AccessLevel.Write, Later), (AclSource.TagGrant, AccessLevel.Write, CreatedAt)],
      rows.OrderBy(r => r.Source).Select(r => (r.Source, r.Level, r.CreatedAt)));
  }

  [Fact]
  public async Task GetEntriesAsync_Bundle_ReturnsOnlyItsEntriesOldestFirst()
  {
    Identity bundle = await AddBundleAsync();
    Identity other = await AddBundleAsync();
    await _repository.AddAsync(bundle, [Read(TestPrincipals.StaffToken)], Later, null, TestContext.Current.CancellationToken);
    await _repository.AddAsync(bundle, [Manage(TestPrincipals.AliceToken)], CreatedAt, null, TestContext.Current.CancellationToken);
    await _repository.AddAsync(other, [Read(TestPrincipals.BobToken)], CreatedAt, null, TestContext.Current.CancellationToken);

    IReadOnlyList<Acl> entries = await _repository.GetEntriesAsync(bundle, TestContext.Current.CancellationToken);

    Assert.Equal([TestPrincipals.AliceToken, TestPrincipals.StaffToken], entries.Select(e => e.PrincipalToken));
  }

  [Fact]
  public async Task ReplaceAsync_NewList_RemovesChangesAndAddsRecordingWhoAndWhen()
  {
    Identity bundle = await AddBundleAsync();
    await _repository.AddAsync(bundle, [Manage(TestPrincipals.AliceToken), Read(TestPrincipals.StaffToken), Read(TestPrincipals.BobToken)], CreatedAt, null, TestContext.Current.CancellationToken);

    bool changed = await _repository.ReplaceAsync(
      bundle,
      [Manage(TestPrincipals.AliceToken), new AccessEntry(TestPrincipals.StaffToken, AccessLevel.Write, AclSource.Person), new AccessEntry(TestPrincipals.CarolToken, AccessLevel.Read, AclSource.Person)],
      Later,
      TestPrincipals.Alice,
      TestContext.Current.CancellationToken);

    Assert.True(changed);
    Dictionary<string, Acl> rows = (await _database.Context.Acls.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)).ToDictionary(a => a.PrincipalToken);
    Assert.Equal(new[] { TestPrincipals.AliceToken, TestPrincipals.CarolToken, TestPrincipals.StaffToken }.Order(StringComparer.Ordinal), rows.Keys.Order(StringComparer.Ordinal));
    Assert.Equal((AccessLevel.Manage, CreatedAt, (Identity?)null), (rows[TestPrincipals.AliceToken].Level, rows[TestPrincipals.AliceToken].CreatedAt, rows[TestPrincipals.AliceToken].CreatedBy));
    Assert.Equal((AccessLevel.Write, AclSource.Person, Later, (Identity?)TestPrincipals.Alice), (rows[TestPrincipals.StaffToken].Level, rows[TestPrincipals.StaffToken].Source, rows[TestPrincipals.StaffToken].CreatedAt, rows[TestPrincipals.StaffToken].CreatedBy));
    Assert.Equal((AccessLevel.Read, Later), (rows[TestPrincipals.CarolToken].Level, rows[TestPrincipals.CarolToken].CreatedAt));
  }

  [Fact]
  public async Task ReplaceAsync_SameList_ChangesNothing()
  {
    Identity bundle = await AddBundleAsync();
    await _repository.AddAsync(bundle, [Manage(TestPrincipals.AliceToken)], CreatedAt, null, TestContext.Current.CancellationToken);

    bool changed = await _repository.ReplaceAsync(bundle, [Manage(TestPrincipals.AliceToken)], Later, TestPrincipals.Alice, TestContext.Current.CancellationToken);

    Assert.False(changed);
    Assert.Equal(CreatedAt, (await _database.Context.Acls.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).CreatedAt);
  }

  [Fact]
  public async Task HoldsManageAnywhereAsync_TokenWithManageSomewhere_IsTrue()
  {
    await _repository.AddAsync(await AddBundleAsync(), [Manage(TestPrincipals.AliceToken), Read(TestPrincipals.StaffToken)], CreatedAt, null, TestContext.Current.CancellationToken);

    Assert.True(await _repository.HoldsManageAnywhereAsync([TestPrincipals.BobToken, TestPrincipals.AliceToken], TestContext.Current.CancellationToken));
    Assert.False(await _repository.HoldsManageAnywhereAsync([TestPrincipals.StaffToken], TestContext.Current.CancellationToken));
    Assert.False(await _repository.HoldsManageAnywhereAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Constructor_NullIdGenerator_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => new AclRepository(_database.Context, null!));
  }

  private static AccessEntry FromTag(AclSource source, AccessLevel level, Identity grant, Identity tag) => new(TestPrincipals.StaffToken, level, source, grant, tag);

  private static AccessEntry Manage(string token) => new(token, AccessLevel.Manage, AclSource.UploadDefault);

  private static AccessEntry Read(string token) => new(token, AccessLevel.Read, AclSource.UploadDefault);

  // ACL rows belong to a bundle (foreign key), so each test makes one first.
  private async Task<Identity> AddBundleAsync()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, CreatedAt, TestPrincipals.Alice);
    _database.Context.Bundles.Add(bundle);
    await _database.Context.SaveChangesAsync();
    return bundle.Id;
  }
}