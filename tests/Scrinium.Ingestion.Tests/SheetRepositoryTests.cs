using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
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
  private static readonly Identity Uploader = TestPrincipals.Alice;
  private static readonly string[] Tokens = ["dept_a"];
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
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 3072, _sourceFile.Id, 2, UploadedAt, TestPrincipals.Bob);
    await _repository.AddAsync(sheet, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(sheet.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Equal((bundle.Id, 3072L, _sourceFile.Id, 2), (loaded.BundleId, loaded.Position, loaded.SourceFileId, loaded.SourceIndex));
    Assert.Equal((UploadedAt, TestPrincipals.Bob), (loaded.UploadedAt, loaded.UploadedBy));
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
  public async Task GetKeysAsync_KnownAndUnknownSheets_ReturnsTheKnownOnesWithTheirBundles()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    Sheet first = await AddSheetAsync(bundle, 1024);
    await AddSheetAsync(bundle, 2048);
    Sheet third = await AddSheetAsync(other, 1024);

    IReadOnlyList<SheetDocumentKey> keys = await _repository.GetKeysAsync([first.Id, third.Id, third.Id, Identity.FromGuid(Guid.NewGuid())], TestContext.Current.CancellationToken);

    Assert.Equal(2, keys.Count);
    Assert.Equal(new HashSet<SheetDocumentKey> { new(bundle.Id, first.Id), new(other.Id, third.Id) }, keys.ToHashSet());
  }

  [Fact]
  public async Task GetKeysAsync_NoSheets_ReturnsEmpty()
  {
    await AddSheetAsync(await AddBundleAsync(), 1024);

    Assert.Empty(await _repository.GetKeysAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetTextSourcesInBundleAsync_SheetsWithEachSource_ReturnsThemInPositionOrderWithTheirSources()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    await AddSheetAsync(bundle, 3072, sourceIndex: 2);
    await AddSheetAsync(bundle, 1024, sourceIndex: 0);
    await AddSheetAsync(bundle, 2048, sourceIndex: 1);
    await AddSheetAsync(other, 1024, sourceIndex: 3);
    await AddPageTextAsync(0, "Typed page");
    await AddPageTextAsync(1, "Scanned page", PageTextSource.Ocr);
    await AddPageTextAsync(3, "Other bundle", PageTextSource.Ocr);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<SheetTextSource> sources = await _repository.GetTextSourcesInBundleAsync(bundle.Id, TestContext.Current.CancellationToken);

    Assert.Equal(
      [new SheetTextSource(_sourceFile.Id, PageTextSource.TextLayer), new SheetTextSource(_sourceFile.Id, PageTextSource.Ocr), new SheetTextSource(_sourceFile.Id, null)],
      sources);
  }

  [Fact]
  public async Task GetTextSourcesInBundleAsync_EmptyOrUnknownBundle_ReturnsEmpty()
  {
    Bundle bundle = await AddBundleAsync();

    Assert.Empty(await _repository.GetTextSourcesInBundleAsync(bundle.Id, TestContext.Current.CancellationToken));
    Assert.Empty(await _repository.GetTextSourcesInBundleAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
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
  public async Task CountInBundlesAsync_SeveralBundles_CountsEachAndLeavesEmptyOnesOut()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    Bundle empty = await AddBundleAsync();
    Bundle notAsked = await AddBundleAsync();
    await AddSheetAsync(bundle, 1024);
    await AddSheetAsync(bundle, 2048);
    await AddSheetAsync(bundle, 3072);
    await AddSheetAsync(other, 1024);
    await AddSheetAsync(notAsked, 1024);

    IReadOnlyDictionary<Identity, int> counts = await _repository.CountInBundlesAsync([bundle.Id, other.Id, empty.Id, bundle.Id], TestContext.Current.CancellationToken);

    Assert.Equal(2, counts.Count);
    Assert.Equal(3, counts[bundle.Id]);
    Assert.Equal(1, counts[other.Id]);
  }

  [Fact]
  public async Task CountInBundlesAsync_NoBundles_ReturnsEmpty()
  {
    Assert.Empty(await _repository.CountInBundlesAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetPageNumbersAsync_SparsePositionsInTwoBundles_RanksWithinEachBundle()
  {
    Bundle bundle = await AddBundleAsync();
    Bundle other = await AddBundleAsync();
    await GrantAsync(bundle, "dept_a");
    await GrantAsync(other, "dept_a");
    Sheet first = await AddSheetAsync(bundle, 1024);
    Sheet second = await AddSheetAsync(bundle, 5000);
    Sheet third = await AddSheetAsync(bundle, 90000);
    Sheet otherFirst = await AddSheetAsync(other, 3000);
    Sheet otherSecond = await AddSheetAsync(other, 4000);

    IReadOnlyList<SheetPageNumber> pages = await _repository.GetPageNumbersAsync(
      [third.Id, first.Id, otherSecond.Id, otherFirst.Id], Tokens, TestContext.Current.CancellationToken);

    Assert.Equal(
      new[] { (first.Id, bundle.Id, 1), (third.Id, bundle.Id, 3), (otherFirst.Id, other.Id, 1), (otherSecond.Id, other.Id, 2) }.OrderBy(p => p.Item1.Value),
      pages.Select(p => (p.SheetId, p.BundleId, p.PageNumber)).OrderBy(p => p.SheetId.Value));
    Assert.DoesNotContain(pages, p => p.SheetId == second.Id);
  }

  [Fact]
  public async Task GetPageNumbersAsync_BundleWithoutACallerToken_LeavesItsSheetsOut()
  {
    Bundle visible = await AddBundleAsync();
    Bundle hidden = await AddBundleAsync();
    await GrantAsync(visible, "user_alice");
    await GrantAsync(hidden, "user_bob");
    Sheet seen = await AddSheetAsync(visible, 1024);
    Sheet unseen = await AddSheetAsync(hidden, 1024);

    IReadOnlyList<SheetPageNumber> pages = await _repository.GetPageNumbersAsync(
      [seen.Id, unseen.Id], ["user_alice", " "], TestContext.Current.CancellationToken);

    Assert.Equal([seen.Id], pages.Select(p => p.SheetId));
  }

  [Fact]
  public async Task GetPageNumbersAsync_MovedSheet_GivesItsNewBundleAndPage()
  {
    Bundle source = await AddBundleAsync();
    Bundle target = await AddBundleAsync();
    await GrantAsync(source, "dept_a");
    await GrantAsync(target, "dept_a");
    Sheet moved = await AddSheetAsync(source, 1024);
    await AddSheetAsync(target, 1024);
    moved.MoveTo(target.Id, 2048);
    await _repository.UpdateAsync(moved, TestContext.Current.CancellationToken);

    SheetPageNumber page = Assert.Single(await _repository.GetPageNumbersAsync([moved.Id], Tokens, TestContext.Current.CancellationToken));

    Assert.Equal((target.Id, 2), (page.BundleId, page.PageNumber));
  }

  [Fact]
  public async Task GetPageNumbersAsync_UnknownIdsNoIdsOrNoTokens_ReturnsNothing()
  {
    Bundle bundle = await AddBundleAsync();
    await GrantAsync(bundle, "dept_a");
    Sheet sheet = await AddSheetAsync(bundle, 1024);

    Assert.Empty(await _repository.GetPageNumbersAsync([Identity.FromGuid(Guid.NewGuid())], Tokens, TestContext.Current.CancellationToken));
    Assert.Empty(await _repository.GetPageNumbersAsync([], Tokens, TestContext.Current.CancellationToken));
    Assert.Empty(await _repository.GetPageNumbersAsync([sheet.Id], [], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetPageNumbersAsync_NullTokens_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    await Assert.ThrowsAsync<ArgumentNullException>(() => _repository.GetPageNumbersAsync([], null!, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(3)]
  public async Task FindVisiblePageAsync_BundleGrantsACallerToken_ReturnsTheSheetsBundleFileAndIndex(int sourceIndex)
  {
    Bundle bundle = await AddBundleAsync();
    await GrantAsync(bundle, "dept_a");
    Sheet sheet = await AddSheetAsync(bundle, (sourceIndex + 1) * 1024, sourceIndex);
    await AddSheetAsync(bundle, 9000, sourceIndex: 4);

    SheetPage? page = await _repository.FindVisiblePageAsync(sheet.Id, ["user_alice", "dept_a"], TestContext.Current.CancellationToken);

    Assert.Equal(new SheetPage(bundle.Id, _sourceFile.Id, sourceIndex), page);
  }

  [Fact]
  public async Task FindVisiblePageAsync_OtherTokensUnknownSheetOrNoTokens_ReturnsNull()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    Bundle hidden = await AddBundleAsync();
    await GrantAsync(hidden, "user_bob");
    Sheet sheet = await AddSheetAsync(hidden, 1024);

    Assert.Null(await _repository.FindVisiblePageAsync(sheet.Id, Tokens, ct));
    Assert.Null(await _repository.FindVisiblePageAsync(Identity.FromGuid(Guid.NewGuid()), ["user_bob"], ct));
    Assert.Null(await _repository.FindVisiblePageAsync(sheet.Id, [], ct));
    Assert.Null(await _repository.FindVisiblePageAsync(sheet.Id, ["", " "], ct));
  }

  [Fact]
  public async Task FindVisiblePageAsync_MovedSheet_FollowsItsNewBundlesAcl()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    Bundle source = await AddBundleAsync();
    Bundle target = await AddBundleAsync();
    await GrantAsync(source, "user_alice");
    await GrantAsync(target, "user_bob");
    Sheet moved = await AddSheetAsync(source, 1024);
    moved.MoveTo(target.Id, 2048);
    await _repository.UpdateAsync(moved, ct);

    Assert.Null(await _repository.FindVisiblePageAsync(moved.Id, ["user_alice"], ct));
    Assert.Equal(new SheetPage(target.Id, _sourceFile.Id, 0), await _repository.FindVisiblePageAsync(moved.Id, ["user_bob"], ct));
  }

  [Fact]
  public async Task FindVisiblePageAsync_AclRowRemoved_ReturnsNullOnTheNextCall()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    Bundle bundle = await AddBundleAsync();
    await GrantAsync(bundle, "dept_a");
    Sheet sheet = await AddSheetAsync(bundle, 1024);
    Assert.NotNull(await _repository.FindVisiblePageAsync(sheet.Id, Tokens, ct));

    _database.Context.Acls.RemoveRange(await _database.Context.Acls.Where(a => a.ResourceId == bundle.Id).ToListAsync(ct));
    await _database.Context.SaveChangesAsync(ct);

    Assert.Null(await _repository.FindVisiblePageAsync(sheet.Id, Tokens, ct));
  }

  [Fact]
  public async Task FindVisiblePageAsync_SeveralMatchingAclRows_ReturnsOnePage()
  {
    Bundle bundle = await AddBundleAsync();
    await GrantAsync(bundle, "dept_a");
    await GrantAsync(bundle, "user_alice");
    Sheet sheet = await AddSheetAsync(bundle, 1024);

    SheetPage? page = await _repository.FindVisiblePageAsync(sheet.Id, ["dept_a", "user_alice"], TestContext.Current.CancellationToken);

    Assert.Equal(new SheetPage(bundle.Id, _sourceFile.Id, 0), page);
  }

  [Fact]
  public async Task FindVisiblePageAsync_NullArgument_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clauses.
    await Assert.ThrowsAsync<ArgumentNullException>(() => _repository.FindVisiblePageAsync(null!, Tokens, TestContext.Current.CancellationToken));
    await Assert.ThrowsAsync<ArgumentNullException>(() => _repository.FindVisiblePageAsync(Identity.FromGuid(Guid.NewGuid()), null!, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetIdsInBundleAsync_SheetsAddedOutOfOrder_ReturnsOnlyThatBundlesIdsByPosition()
  {
    Bundle bundle = await AddBundleAsync();
    Sheet third = await AddSheetAsync(bundle, 9000);
    Sheet first = await AddSheetAsync(bundle, 1024);
    Sheet second = await AddSheetAsync(bundle, 1500);
    await AddSheetAsync(await AddBundleAsync(), 1);

    IReadOnlyList<Identity> ids = await _repository.GetIdsInBundleAsync(bundle.Id, TestContext.Current.CancellationToken);

    Assert.Equal([first.Id, second.Id, third.Id], ids);
  }

  [Fact]
  public async Task GetIdsInBundleAsync_EmptyOrUnknownBundle_ReturnsEmpty()
  {
    Bundle empty = await AddBundleAsync();
    await AddSheetAsync(await AddBundleAsync(), 1024);

    Assert.Empty(await _repository.GetIdsInBundleAsync(empty.Id, TestContext.Current.CancellationToken));
    Assert.Empty(await _repository.GetIdsInBundleAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetIdsInBundleAsync_NullBundle_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    await Assert.ThrowsAsync<ArgumentNullException>(() => _repository.GetIdsInBundleAsync(null!, TestContext.Current.CancellationToken));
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

  private async Task GrantAsync(Bundle bundle, string token)
  {
    _database.Context.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, token, AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
    await _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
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

  [Fact]
  public async Task Loads_PageWithBarcodes_SetThemInOrderOnItsSheetOnly()
  {
    // ING-8: by id for the inspector, by ids and by bundle for the search index.
    CancellationToken ct = TestContext.Current.CancellationToken;
    Bundle bundle = await AddBundleAsync();
    Sheet first = await AddSheetAsync(bundle, 1024, sourceIndex: 0);
    Sheet second = await AddSheetAsync(bundle, 2048, sourceIndex: 1);
    BarcodeCorners corners = new BarcodeCorners(new(0.1, 0.1), new(0.3, 0.1), new(0.3, 0.2), new(0.1, 0.2));
    _database.Context.PageBarcodes.AddRange(
      PageBarcode.Create(_sourceFile.Id, 1, 1, BarcodeType.Qr, "second", corners),
      PageBarcode.Create(_sourceFile.Id, 1, 0, BarcodeType.Code128, "first", corners));
    await _database.Context.SaveChangesAsync(ct);
    _database.Context.ChangeTracker.Clear();

    Sheet? byId = await _repository.GetByIdAsync(second.Id, ct);
    IReadOnlyList<Sheet> byIds = await _repository.GetByIdsAsync([first.Id, second.Id], ct);
    IReadOnlyList<Sheet> byBundle = await _repository.GetByBundleAsync(bundle.Id, ct);

    Assert.All(
      [byId, byIds.Single(s => s.Id == second.Id), byBundle.Single(s => s.Id == second.Id)],
      s => Assert.Equal([(BarcodeType.Code128, "first", corners), (BarcodeType.Qr, "second", corners)], (s?.Barcodes ?? []).Select(b => (b.Type, b.Value, b.Corners))));
    Assert.Empty(byIds.Single(s => s.Id == first.Id).Barcodes);
    Assert.Empty(byBundle.Single(s => s.Id == first.Id).Barcodes);
  }
}