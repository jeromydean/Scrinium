using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

public sealed class AclRepositoryTests : IDisposable
{
  private readonly SqliteTestDatabase _database = new();
  private readonly SequentialIdGenerator _ids = new();
  private readonly AclRepository _repository;

  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
  private long _lastNumber;

  public AclRepositoryTests()
  {
    _repository = new AclRepository(_database.Context, _ids);
  }

  [Fact]
  public async Task AddAsync_TwoTokens_GivesEachRowTheGeneratorsNextId()
  {
    Identity resourceId = await AddBundleAsync();

    await _repository.AddAsync(resourceId, ["role_admin", "user_alice"], TestContext.Current.CancellationToken);

    List<Acl> rows = await _database.Context.Acls.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(SequentialIdGenerator.Expected(1), rows.Single(a => a.PrincipalToken == "role_admin").Id);
    Assert.Equal(SequentialIdGenerator.Expected(2), rows.Single(a => a.PrincipalToken == "user_alice").Id);
    Assert.All(rows, a => Assert.Equal(resourceId, a.ResourceId));
  }

  [Fact]
  public async Task AddAsync_DuplicateToken_UsesOneIdPerDistinctToken()
  {
    await _repository.AddAsync(await AddBundleAsync(), ["user_alice", "user_alice"], TestContext.Current.CancellationToken);

    Acl row = Assert.Single(await _database.Context.Acls.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
    Assert.Equal(SequentialIdGenerator.Expected(1), row.Id);
    Assert.Equal(1, _ids.Count);
  }

  [Fact]
  public async Task AddAsync_NoTokens_UsesNoIds()
  {
    await _repository.AddAsync(await AddBundleAsync(), [], TestContext.Current.CancellationToken);

    Assert.Empty(_database.Context.Acls);
    Assert.Equal(0, _ids.Count);
  }

  [Fact]
  public void Constructor_NullIdGenerator_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => new AclRepository(_database.Context, null!));
  }

  [Fact]
  public async Task RemoveAllAsync_Bundle_RemovesOnlyItsRows()
  {
    Identity bundle = await AddBundleAsync();
    Identity other = await AddBundleAsync();
    await _repository.AddAsync(bundle, ["user_alice", "role_admin"], TestContext.Current.CancellationToken);
    await _repository.AddAsync(other, ["user_bob"], TestContext.Current.CancellationToken);

    await _repository.RemoveAllAsync(bundle, TestContext.Current.CancellationToken);

    Assert.Empty(await _repository.GetTokensForResourceAsync(bundle, TestContext.Current.CancellationToken));
    Assert.Equal(["user_bob"], await _repository.GetTokensForResourceAsync(other, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_UnknownBundle_IsRejectedByForeignKey()
  {
    await Assert.ThrowsAsync<DbUpdateException>(() => _repository.AddAsync(Identity.FromGuid(Guid.NewGuid()), ["user_alice"], TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  // ACL rows belong to a bundle (foreign key), so each test makes one first.
  private async Task<Identity> AddBundleAsync()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, CreatedAt, "alice");
    _database.Context.Bundles.Add(bundle);
    await _database.Context.SaveChangesAsync();
    return bundle.Id;
  }
}