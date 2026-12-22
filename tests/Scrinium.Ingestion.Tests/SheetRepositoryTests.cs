using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// Lives here because this project already has the SQLite provider (see PLAN.md).
public sealed class SheetRepositoryTests : IDisposable
{
  private readonly SqliteTestDatabase _database = new();
  private readonly SheetRepository _repository;
  private readonly BundleRepository _bundleRepository;
  private readonly SourceFile _sourceFile;
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 10, 15, 30, TimeSpan.Zero);
  private const string Uploader = "alice";
  private long _lastNumber;

  public SheetRepositoryTests()
  {
    _repository = new SheetRepository(_database.Context);
    _bundleRepository = new BundleRepository(_database.Context);
    _sourceFile = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), 5);
    _database.Context.SourceFiles.Add(_sourceFile);
    _database.Context.SaveChanges();
  }

  [Fact]
  public async Task GetByIdAsync_Sheet_RoundTripsBundlePositionAndUploadFacts()
  {
    Bundle bundle = await AddBundleAsync();
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 3072, _sourceFile.Id, 2, UploadedAt, "bob");
    await _repository.AddAsync(sheet, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(sheet.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Equal((bundle.Id, 3072L, _sourceFile.Id, 2), (loaded.BundleId, loaded.Position, loaded.SourceFileId, loaded.SourceIndex));
    Assert.Equal((UploadedAt, "bob"), (loaded.UploadedAt, loaded.UploadedBy));
  }

  [Theory]
  [InlineData("Page text")]
  [InlineData("")]
  public async Task GetByIdAsync_PageHasText_SetsPageText(string text)
  {
    Sheet sheet = await AddSheetAsync(await AddBundleAsync(), 1024, sourceIndex: 0);
    await AddPageTextAsync(0, text);
    await AddPageTextAsync(1, "Another page");
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(sheet.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Equal(text, loaded.PageText);
  }

  [Fact]
  public async Task GetByIdAsync_PageWithoutTextRow_LeavesPageTextNull()
  {
    Sheet sheet = await AddSheetAsync(await AddBundleAsync(), 1024, sourceIndex: 0);
    await AddPageTextAsync(1, "Another page");
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(sheet.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Null(loaded.PageText);
    Assert.Null(loaded.PageTextSource);
  }

  [Theory]
  [InlineData(PageTextSource.TextLayer)]
  [InlineData(PageTextSource.Ocr)]
  public async Task GetByIdAsync_PageHasText_SetsItsSource(PageTextSource source)
  {
    Sheet sheet = await AddSheetAsync(await AddBundleAsync(), 1024, sourceIndex: 0);
    await AddPageTextAsync(0, "Scanned words", source);
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(sheet.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Equal(source, loaded.PageTextSource);
  }

  [Fact]
  public async Task GetByIdAsync_Unknown_ReturnsNull()
  {
    Assert.Null(await _repository.GetByIdAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetByBundleAsync_SheetsAddedOutOfOrder_ReturnsThemByPosition()
  {
    Bundle bundle = await AddBundleAsync();
    Sheet third = await AddSheetAsync(bundle, 9000);
    Sheet first = await AddSheetAsync(bundle, 1024);
    Sheet second = await AddSheetAsync(bundle, 1500);
    await AddSheetAsync(await AddBundleAsync(), 1);

    IReadOnlyList<Sheet> sheets = await _repository.GetByBundleAsync(bundle.Id, TestContext.Current.CancellationToken);

    Assert.Equal([first.Id, second.Id, third.Id], sheets.Select(s => s.Id));
  }

  [Fact]
  public async Task GetByBundleAsync_SomePagesHaveText_SetsEachSheetsPageText()
  {
    Bundle bundle = await AddBundleAsync();
    await AddSheetAsync(bundle, 1024, sourceIndex: 1);
    await AddSheetAsync(bundle, 2048, sourceIndex: 2);
    await AddPageTextAsync(1, "Page one");
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<Sheet> sheets = await _repository.GetByBundleAsync(bundle.Id, TestContext.Current.CancellationToken);

    Assert.Equal(["Page one", null], sheets.Select(s => s.PageText));
  }

  [Fact]
  public async Task GetByBundleAsync_TextsFromBothSources_SetsEachSheetsSource()
  {
    Bundle bundle = await AddBundleAsync();
    await AddSheetAsync(bundle, 1024, sourceIndex: 0);
    await AddSheetAsync(bundle, 2048, sourceIndex: 1);
    await AddSheetAsync(bundle, 3072, sourceIndex: 2);
    await AddPageTextAsync(0, "Text layer", PageTextSource.TextLayer);
    await AddPageTextAsync(1, "Scanned", PageTextSource.Ocr);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<Sheet> sheets = await _repository.GetByBundleAsync(bundle.Id, TestContext.Current.CancellationToken);

    Assert.Equal([PageTextSource.TextLayer, PageTextSource.Ocr, (PageTextSource?)null], sheets.Select(s => s.PageTextSource));
  }

  [Fact]
  public async Task GetByBundleAsync_EmptyBundle_ReturnsEmpty()
  {
    Bundle bundle = await AddBundleAsync();

    Assert.Empty(await _repository.GetByBundleAsync(bundle.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetKeysInBundlesAsync_TwoOfThreeBundles_ReturnsOnlyTheirSheets()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    Bundle skipped = await AddBundleAsync();
    Sheet first = await AddSheetAsync(bundle, 1024);
    Sheet second = await AddSheetAsync(bundle, 2048);
    Sheet third = await AddSheetAsync(other, 1024);
    await AddSheetAsync(skipped, 1024);

    IReadOnlyList<SheetDocumentKey> keys = await _repository.GetKeysInBundlesAsync([bundle.Id, other.Id], TestContext.Current.CancellationToken);

    Assert.Equal(
      new HashSet<SheetDocumentKey> { new(bundle.Id, first.Id), new(bundle.Id, second.Id), new(other.Id, third.Id) },
      keys.ToHashSet());
  }

  [Fact]
  public async Task GetKeysInBundlesAsync_NoBundles_ReturnsEmpty()
  {
    await AddSheetAsync(await AddBundleAsync(), 1024);

    Assert.Empty(await _repository.GetKeysInBundlesAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task CountInBundleAsync_CountsOnlyThatBundlesSheets()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    Bundle empty = await AddBundleAsync();
    await AddSheetAsync(bundle, 1024);
    await AddSheetAsync(bundle, 2048);
    await AddSheetAsync(other, 1024);

    Assert.Equal(2, await _repository.CountInBundleAsync(bundle.Id, TestContext.Current.CancellationToken));
    Assert.Equal(0, await _repository.CountInBundleAsync(empty.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetPageNumbersAsync_SparsePositionsInTwoBundles_RanksWithinEachBundle()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    Sheet first = await AddSheetAsync(bundle, 1024);
    Sheet second = await AddSheetAsync(bundle, 5000);
    Sheet third = await AddSheetAsync(bundle, 90000);
    Sheet otherFirst = await AddSheetAsync(other, 3000);
    Sheet otherSecond = await AddSheetAsync(other, 4000);

    IReadOnlyDictionary<Identity, int> pages = await _repository.GetPageNumbersAsync(
      [third.Id, first.Id, otherSecond.Id, otherFirst.Id], TestContext.Current.CancellationToken);

    Assert.Equal(4, pages.Count);
    Assert.Equal(1, pages[first.Id]);
    Assert.Equal(3, pages[third.Id]);
    Assert.Equal(1, pages[otherFirst.Id]);
    Assert.Equal(2, pages[otherSecond.Id]);
    Assert.False(pages.ContainsKey(second.Id));
  }

  [Fact]
  public async Task GetPageNumbersAsync_UnknownAndNoIds_LeavesThemOut()
  {
    await AddSheetAsync(await AddBundleAsync(), 1024);

    Assert.Empty(await _repository.GetPageNumbersAsync([Identity.FromGuid(Guid.NewGuid())], TestContext.Current.CancellationToken));
    Assert.Empty(await _repository.GetPageNumbersAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateAsync_MovedSheet_PersistsNewBundleAndPosition()
  {
    Bundle source = await AddBundleAsync();
    Bundle target = await AddBundleAsync();
    Sheet sheet = await AddSheetAsync(source, 1024);

    sheet.MoveTo(target.Id, 7168);
    await _repository.UpdateAsync(sheet, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Sheet stored = await _database.Context.Sheets.SingleAsync(s => s.Id == sheet.Id, TestContext.Current.CancellationToken);
    Assert.Equal((target.Id, 7168L), (stored.BundleId, stored.Position));
  }

  [Fact]
  public async Task AddAsync_SheetOfUnknownBundle_IsRejectedByForeignKey()
  {
    Sheet orphan = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, _sourceFile.Id, 0, UploadedAt, Uploader);

    await Assert.ThrowsAsync<DbUpdateException>(() => _repository.AddAsync(orphan, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_DuplicatePositionInBundle_IsRejectedByUniqueIndex()
  {
    Bundle bundle = await AddBundleAsync();
    await AddSheetAsync(bundle, 1024);

    await Assert.ThrowsAsync<DbUpdateException>(() => AddSheetAsync(bundle, 1024));
  }

  [Fact]
  public async Task AddAsync_SamePositionInDifferentBundles_IsAllowed()
  {
    Bundle first = await AddBundleAsync();
    Bundle second = await AddBundleAsync();

    await AddSheetAsync(first, 1024);
    await AddSheetAsync(second, 1024);

    Assert.Single(await _repository.GetByBundleAsync(first.Id, TestContext.Current.CancellationToken));
    Assert.Single(await _repository.GetByBundleAsync(second.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetByIdsAsync_Sheets_ReturnsEachWithItsPageText()
  {
    Bundle bundle = await AddBundleAsync();
    Sheet first = await AddSheetAsync(bundle, 1024, sourceIndex: 0);
    Sheet second = await AddSheetAsync(bundle, 2048, sourceIndex: 1);
    await AddPageTextAsync(0, "First text");
    await AddPageTextAsync(1, "Second text");
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<Sheet> loaded = await _repository.GetByIdsAsync([first.Id, second.Id], TestContext.Current.CancellationToken);

    Dictionary<Identity, Sheet> byId = loaded.ToDictionary(s => s.Id);
    Assert.Equal("First text", byId[first.Id].PageText);
    Assert.Equal("Second text", byId[second.Id].PageText);
    Assert.Equal(bundle.Id, byId[second.Id].BundleId);
  }

  [Fact]
  public async Task GetByIdsAsync_UnknownAndRepeatedIds_ReturnsEachKnownSheetOnce()
  {
    Sheet sheet = await AddSheetAsync(await AddBundleAsync(), 1024);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<Sheet> loaded = await _repository.GetByIdsAsync([sheet.Id, Identity.FromGuid(Guid.NewGuid()), sheet.Id], TestContext.Current.CancellationToken);

    Assert.Equal(sheet.Id, Assert.Single(loaded).Id);
  }

  [Fact]
  public async Task GetByIdsAsync_NoIds_ReturnsEmpty()
  {
    await AddSheetAsync(await AddBundleAsync(), 1024);

    Assert.Empty(await _repository.GetByIdsAsync([], TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private async Task<Bundle> AddBundleAsync()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, UploadedAt, Uploader);
    await _bundleRepository.AddAsync(bundle);
    return bundle;
  }

  private async Task<Sheet> AddSheetAsync(Bundle bundle, long position, int sourceIndex = 0)
  {
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, _sourceFile.Id, sourceIndex, UploadedAt, Uploader);
    await _repository.AddAsync(sheet);
    return sheet;
  }

  private async Task AddPageTextAsync(int sourceIndex, string text, PageTextSource source = PageTextSource.TextLayer)
  {
    _database.Context.PageTexts.Add(PageText.Create(_sourceFile.Id, sourceIndex, text, source));
    await _database.Context.SaveChangesAsync();
  }
}