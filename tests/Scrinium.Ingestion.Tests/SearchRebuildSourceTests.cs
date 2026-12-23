using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// ADMIN-1: the SQLite path. The PostgreSQL key range scan is covered by SearchIndexRebuildStoreTests in tests/Scrinium.Containers.Tests.
public sealed class SearchRebuildSourceTests : IDisposable
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly SearchRebuildSource _source;
  private long _documentNumber;

  public SearchRebuildSourceTests()
  {
    _source = new SearchRebuildSource(_database.Context);
  }

  public void Dispose() => _database.Dispose();

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task NextBundleIdsAsync_Pages_WalkEveryBundleOnceInKeyOrder()
  {
    List<Identity> bundles = [AddBundle(2), AddBundle(1), AddBundle(3)];
    List<Guid> expected = [.. bundles.Select(b => b.Value).Order()];

    IReadOnlyList<Identity> first = await _source.NextBundleIdsAsync(null, 2, Ct);
    IReadOnlyList<Identity> second = await _source.NextBundleIdsAsync(first[^1], 2, Ct);
    IReadOnlyList<Identity> third = await _source.NextBundleIdsAsync(second[^1], 2, Ct);

    Assert.Equal(expected, first.Concat(second).Select(b => b.Value));
    Assert.Single(second);
    Assert.Empty(third);
  }

  [Fact]
  public async Task NextBundleIdsAsync_ZeroCount_ThrowsArgumentOutOfRangeException()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _source.NextBundleIdsAsync(null, 0, Ct));
  }

  [Fact]
  public async Task CountAsync_BundlesWithSheets_CountsBoth()
  {
    AddBundle(2);
    AddBundle(3);

    Assert.Equal((5L, 2L), (await _source.CountSheetsAsync(Ct), await _source.CountBundlesAsync(Ct)));
  }

  [Fact]
  public async Task CountBundlesAsync_ABundleWithoutSheets_IsNotCounted()
  {
    AddBundle(2);
    AddBundle(0);

    Assert.Equal((2L, 1L), (await _source.CountSheetsAsync(Ct), await _source.CountBundlesAsync(Ct)));
  }

  [Fact]
  public async Task CountAsync_Empty_IsZero()
  {
    Assert.Equal((0L, 0L), (await _source.CountSheetsAsync(Ct), await _source.CountBundlesAsync(Ct)));
  }

  private Identity AddBundle(int sheets)
  {
    SourceFile sourceFile = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), Math.Max(1, sheets));
    _database.Context.SourceFiles.Add(sourceFile);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_documentNumber, UploadedAt, TestPrincipals.Alice);
    _database.Context.Bundles.Add(bundle);
    long position = SheetPositions.First;
    for (int i = 0; i < sheets; i++)
    {
      _database.Context.Sheets.Add(Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, sourceFile.Id, i, UploadedAt, TestPrincipals.Alice));
      position = SheetPositions.After(position);
    }

    _database.Context.SaveChanges();
    return bundle.Id;
  }
}