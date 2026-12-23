using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

public sealed class BundleRepositoryTests : IDisposable
{
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
  private readonly SqliteTestDatabase _database = new();
  private readonly BundleRepository _repository;
  private readonly AclRepository _aclRepository;
  private readonly SourceFile _sourceFile;
  private long _lastNumber;

  public BundleRepositoryTests()
  {
    _repository = new BundleRepository(_database.Context);
    _aclRepository = new AclRepository(_database.Context, new SequentialIdGenerator());
    _sourceFile = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), 3);
    _database.Context.SourceFiles.Add(_sourceFile);
    _database.Context.SaveChanges();
  }

  [Fact]
  public async Task GetByIdAsync_BundleWithAcl_ReturnsFieldsAndTokens()
  {
    Bundle bundle = await AddBundleAsync();
    await _aclRepository.AddAsync(bundle.Id, AccessEntry.ForTokens(["user_alice", "role_admin"], AccessLevel.Manage, AclSource.Person), DateTimeOffset.UnixEpoch, null, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Bundle? loaded = await _repository.GetByIdAsync(bundle.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Equal((bundle.DocumentNumber, CreatedAt, CreatedAt, TestPrincipals.Alice), (loaded.DocumentNumber, loaded.CreatedAt, loaded.UpdatedAt, loaded.CreatedBy));
    Assert.Equal(["role_admin", "user_alice"], loaded.AllowedAccessTokens.Order());
  }

  [Fact]
  public async Task GetByIdAsync_RowsPerSource_LoadsEachRowAndEachTokenOnce()
  {
    Bundle bundle = await AddBundleAsync();
    Identity grant = Identity.FromGuid(Guid.NewGuid());
    Identity tag = Identity.FromGuid(Guid.NewGuid());
    AccessEntry direct = new("group_staff", AccessLevel.Read, AclSource.Person);
    AccessEntry fromTag = new("group_staff", AccessLevel.Write, AclSource.TagGrant, grant, tag);
    await _aclRepository.AddAsync(bundle.Id, [direct, fromTag], DateTimeOffset.UnixEpoch, null, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Bundle? loaded = await _repository.GetByIdAsync(bundle.Id, TestContext.Current.CancellationToken);
    Bundle many = Assert.Single(await _repository.GetByIdsAsync([bundle.Id], TestContext.Current.CancellationToken));

    Assert.NotNull(loaded);
    Assert.Equal([direct, fromTag], loaded.AccessEntries.OrderBy(e => e.Source));
    Assert.Equal([direct, fromTag], many.AccessEntries.OrderBy(e => e.Source));
    Assert.Equal(["group_staff"], loaded.AllowedAccessTokens);
  }

  [Fact]
  public async Task GetByIdAsync_Unknown_ReturnsNull()
  {
    Assert.Null(await _repository.GetByIdAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetByIdsAsync_KnownUnknownAndRepeated_ReturnsEachKnownBundleOnceWithItsTokens()
  {
    Bundle first = await AddBundleAsync();
    Bundle second = await AddBundleAsync();
    await _aclRepository.AddAsync(first.Id, AccessEntry.ForTokens(["user_alice"], AccessLevel.Manage, AclSource.Person), DateTimeOffset.UnixEpoch, null, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<Bundle> loaded = await _repository.GetByIdsAsync(
      [first.Id, second.Id, first.Id, Identity.FromGuid(Guid.NewGuid())], TestContext.Current.CancellationToken);

    Dictionary<Identity, Bundle> byId = loaded.ToDictionary(b => b.Id);
    Assert.Equal(2, byId.Count);
    Assert.Equal(["user_alice"], byId[first.Id].AllowedAccessTokens);
    Assert.Empty(byId[second.Id].AllowedAccessTokens);
  }

  [Fact]
  public async Task GetByIdsAsync_NoIds_ReturnsEmpty()
  {
    await AddBundleAsync();

    Assert.Empty(await _repository.GetByIdsAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_DuplicateDocumentNumber_IsRejectedByUniqueIndex()
  {
    await _repository.AddAsync(Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 7, CreatedAt, TestPrincipals.Alice), TestContext.Current.CancellationToken);

    await Assert.ThrowsAsync<DbUpdateException>(() =>
      _repository.AddAsync(Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 7, CreatedAt, TestPrincipals.Bob), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateAsync_Touched_PersistsUpdatedAt()
  {
    Bundle bundle = await AddBundleAsync();
    DateTimeOffset later = CreatedAt.AddHours(1);

    bundle.Touch(later);
    await _repository.UpdateAsync(bundle, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Bundle stored = await _database.Context.Bundles.SingleAsync(b => b.Id == bundle.Id, TestContext.Current.CancellationToken);
    Assert.Equal(later, stored.UpdatedAt);
  }

  [Fact]
  public async Task DeleteAsync_EmptyBundle_RemovesItAndItsAclRows()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    await _aclRepository.AddAsync(bundle.Id, AccessEntry.ForTokens(["user_alice", "role_admin"], AccessLevel.Manage, AclSource.Person), DateTimeOffset.UnixEpoch, null, TestContext.Current.CancellationToken);
    await _aclRepository.AddAsync(other.Id, AccessEntry.ForTokens(["user_bob"], AccessLevel.Manage, AclSource.Person), DateTimeOffset.UnixEpoch, null, TestContext.Current.CancellationToken);

    await _repository.DeleteAsync(bundle, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Assert.False(await _database.Context.Bundles.AnyAsync(b => b.Id == bundle.Id, TestContext.Current.CancellationToken));
    Assert.Equal(["user_bob"], await _database.Context.Acls.Select(a => a.PrincipalToken).ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DeleteAsync_BundleWithSheets_IsRejectedByForeignKey()
  {
    Bundle bundle = await AddBundleAsync();
    await AddSheetAsync(bundle, 1024);

    await Assert.ThrowsAsync<DbUpdateException>(() => _repository.DeleteAsync(bundle, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task LockAsync_ExistingBundle_Returns()
  {
    Bundle bundle = await AddBundleAsync();

    await _repository.LockAsync(bundle.Id, TestContext.Current.CancellationToken);
  }

  [Fact]
  public async Task LockAsync_UnknownBundle_ThrowsKeyNotFoundException()
  {
    await Assert.ThrowsAsync<KeyNotFoundException>(() => _repository.LockAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetNextPositionAsync_EmptyBundle_ReturnsFirst()
  {
    Bundle bundle = await AddBundleAsync();

    Assert.Equal(SheetPositions.First, await _repository.GetNextPositionAsync(bundle.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetNextPositionAsync_BundleWithSheets_ReturnsOneStepAfterTheLast()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    await AddSheetAsync(bundle, 1024);
    await AddSheetAsync(bundle, 5000);
    await AddSheetAsync(other, 90000);

    Assert.Equal(5000 + SheetPositions.Step, await _repository.GetNextPositionAsync(bundle.Id, TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private async Task<Bundle> AddBundleAsync()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, CreatedAt, TestPrincipals.Alice);
    await _repository.AddAsync(bundle);
    return bundle;
  }

  private async Task AddSheetAsync(Bundle bundle, long position)
  {
    _database.Context.Sheets.Add(Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, _sourceFile.Id, 0, CreatedAt, TestPrincipals.Alice));
    await _database.Context.SaveChangesAsync();
  }
}