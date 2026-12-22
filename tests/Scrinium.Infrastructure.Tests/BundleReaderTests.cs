using Moq;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Infrastructure.Tests;

public class BundleReaderTests
{
  private static readonly string[] CallerTokens = ["user_alice", "dept_finance"];
  private static readonly string[] BundleAcl = ["dept_finance"];
  private static readonly string[] OtherAcl = ["user_bob"];

  private readonly Mock<IBundleRepository> _bundles = new();
  private readonly Mock<ISheetRepository> _sheets = new();
  private readonly Mock<IStorageService> _storage = new();
  private readonly Mock<ISourceFileRepository> _sourceFiles = new();
  private readonly Mock<IRenditionRequestRepository> _renditionRequests = new();
  private readonly Identity _sourceFileId = Identity.FromGuid(Guid.NewGuid());
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
  private const string Uploader = "alice";
  private long _lastNumber = 10422;

  [Fact]
  public async Task GetSheetsAsync_VisibleBundle_ReturnsItsSheetsInPositionOrderWithDocumentNumber()
  {
    Bundle bundle = SetupBundle(BundleAcl);
    Sheet first = CreateSheet(bundle, 1024);
    Sheet second = CreateSheet(bundle, 5000);
    _sheets.Setup(s => s.GetByBundleAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync([first, second]);

    BundleSheetsResult result = await CreateReader().GetSheetsAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken);

    BundleSheetsResult.Found found = Assert.IsType<BundleSheetsResult.Found>(result);
    Assert.Equal(bundle.Id, found.Bundle.BundleId);
    Assert.Equal(10423, found.Bundle.DocumentNumber);
    Assert.Equal([first.Id, second.Id], found.Bundle.Sheets.Select(s => s.Id));
  }

  [Fact]
  public async Task GetSheetsAsync_UnknownId_ReturnsNotFound()
  {
    BundleSheetsResult result = await CreateReader().GetSheetsAsync(Identity.FromGuid(Guid.NewGuid()), CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<BundleSheetsResult.NotFound>(result);
  }

  [Fact]
  public async Task GetSheetsAsync_BundleSharesNoTokenWithCaller_ReturnsNotFoundWithoutLoadingSheets()
  {
    Bundle bundle = SetupBundle(OtherAcl);

    BundleSheetsResult result = await CreateReader().GetSheetsAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<BundleSheetsResult.NotFound>(result);
    _sheets.Verify(s => s.GetByBundleAsync(It.IsAny<Identity>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetSheetsAsync_NullTokens_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    await Assert.ThrowsAsync<ArgumentNullException>(() => CreateReader().GetSheetsAsync(Identity.FromGuid(Guid.NewGuid()), null!, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetPageNumbersAsync_SheetsFoundInTheirBundle_ReturnsTheirPageNumbersWithTheCallerTokens()
  {
    Identity bundle = Identity.FromGuid(Guid.NewGuid());
    Identity first = Identity.FromGuid(Guid.NewGuid());
    Identity second = Identity.FromGuid(Guid.NewGuid());
    _sheets
      .Setup(s => s.GetPageNumbersAsync(It.Is<IReadOnlyCollection<Identity>>(ids => ids.Count == 2), CallerTokens, It.IsAny<CancellationToken>()))
      .ReturnsAsync([new SheetPageNumber(first, bundle, 1), new SheetPageNumber(second, bundle, 4)]);

    IReadOnlyDictionary<Identity, int> pages = await CreateReader().GetPageNumbersAsync(
      [new SheetDocumentKey(bundle, first), new SheetDocumentKey(bundle, second), new SheetDocumentKey(bundle, first)], CallerTokens, TestContext.Current.CancellationToken);

    Assert.Equal(1, pages[first]);
    Assert.Equal(4, pages[second]);
    Assert.Equal(2, pages.Count);
  }

  [Fact]
  public async Task GetPageNumbersAsync_SheetMovedToAnotherBundle_LeavesItOut()
  {
    Identity foundIn = Identity.FromGuid(Guid.NewGuid());
    Identity movedTo = Identity.FromGuid(Guid.NewGuid());
    Identity sheet = Identity.FromGuid(Guid.NewGuid());
    _sheets
      .Setup(s => s.GetPageNumbersAsync(It.IsAny<IReadOnlyCollection<Identity>>(), CallerTokens, It.IsAny<CancellationToken>()))
      .ReturnsAsync([new SheetPageNumber(sheet, movedTo, 1)]);

    IReadOnlyDictionary<Identity, int> pages = await CreateReader().GetPageNumbersAsync([new SheetDocumentKey(foundIn, sheet)], CallerTokens, TestContext.Current.CancellationToken);

    Assert.Empty(pages);
  }

  [Fact]
  public async Task GetPageNumbersAsync_NoSheets_ReturnsEmptyWithoutAQuery()
  {
    IReadOnlyDictionary<Identity, int> pages = await CreateReader().GetPageNumbersAsync([], CallerTokens, TestContext.Current.CancellationToken);

    Assert.Empty(pages);
    _sheets.Verify(s => s.GetPageNumbersAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetPageNumbersAsync_NullTokens_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    await Assert.ThrowsAsync<ArgumentNullException>(() => CreateReader().GetPageNumbersAsync([], null!, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(RenditionKind.Page)]
  [InlineData(RenditionKind.Preview)]
  [InlineData(RenditionKind.Thumbnail)]
  public async Task OpenRenditionAsync_SheetOfVisibleBundle_OpensItsRenditionKey(RenditionKind kind)
  {
    Bundle bundle = SetupBundle(BundleAcl);
    Sheet sheet = SetupSheet(bundle, 2048, sourceIndex: 4);
    StoredBlob blob = SetupBlob(RenditionKeys.For(_sourceFileId, 4, kind));

    RenditionResult result = await CreateReader().OpenRenditionAsync(sheet.Id, kind, CallerTokens, TestContext.Current.CancellationToken);

    RenditionResult.Found found = Assert.IsType<RenditionResult.Found>(result);
    Assert.Same(blob, found.Blob);
  }

  [Fact]
  public async Task OpenRenditionAsync_NoAccessToBundle_ReturnsNotFoundWithoutCallingStorage()
  {
    Bundle bundle = SetupBundle(OtherAcl);
    Sheet sheet = SetupSheet(bundle, 1024);

    RenditionResult result = await CreateReader().OpenRenditionAsync(sheet.Id, RenditionKind.Thumbnail, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<RenditionResult.NotFound>(result);
    _storage.Verify(s => s.OpenBlobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData(RenditionKind.Preview)]
  [InlineData(RenditionKind.Thumbnail)]
  [InlineData(RenditionKind.Page)]
  public async Task OpenRenditionAsync_BlobMissingForAPageOfAReadyFile_RequestsItAndReturnsRendering(RenditionKind kind)
  {
    Sheet sheet = SetupSheet(SetupBundle(BundleAcl), 1024, sourceIndex: 2);
    SetupSourceFile(pageCount: 3, ready: true);

    RenditionResult result = await CreateReader().OpenRenditionAsync(sheet.Id, kind, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<RenditionResult.Rendering>(result);
    // The call is the behavior: the processing worker renders what is requested.
    _renditionRequests.Verify(r => r.AddIfMissingAsync(_sourceFileId, 2, kind, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task OpenRenditionAsync_BlobMissingAndRenderingFailedBefore_ReturnsRenditionMissingWithoutARequest()
  {
    Sheet sheet = SetupSheet(SetupBundle(BundleAcl), 1024);
    SetupSourceFile(pageCount: 1, ready: true);
    _renditionRequests.Setup(r => r.HasFailedAsync(_sourceFileId, 0, RenditionKind.Preview, It.IsAny<CancellationToken>())).ReturnsAsync(true);

    RenditionResult result = await CreateReader().OpenRenditionAsync(sheet.Id, RenditionKind.Preview, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<RenditionResult.RenditionMissing>(result);
    _renditionRequests.Verify(r => r.AddIfMissingAsync(It.IsAny<Identity>(), It.IsAny<int>(), It.IsAny<RenditionKind>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData(3, false, 0)]
  [InlineData(3, true, 3)]
  [InlineData(3, true, 7)]
  public async Task OpenRenditionAsync_BlobMissingAndFileNotReadyOrPagePastTheEnd_ReturnsRenditionMissingWithoutARequest(int pageCount, bool ready, int sourceIndex)
  {
    Sheet sheet = SetupSheet(SetupBundle(BundleAcl), 1024, sourceIndex);
    SetupSourceFile(pageCount, ready);

    RenditionResult result = await CreateReader().OpenRenditionAsync(sheet.Id, RenditionKind.Thumbnail, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<RenditionResult.RenditionMissing>(result);
    _renditionRequests.Verify(r => r.AddIfMissingAsync(It.IsAny<Identity>(), It.IsAny<int>(), It.IsAny<RenditionKind>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task OpenRenditionAsync_BlobAndSourceFileMissing_ReturnsRenditionMissing()
  {
    Sheet sheet = SetupSheet(SetupBundle(BundleAcl), 1024);

    RenditionResult result = await CreateReader().OpenRenditionAsync(sheet.Id, RenditionKind.Preview, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<RenditionResult.RenditionMissing>(result);
  }

  [Fact]
  public async Task OpenRenditionAsync_UnknownSheet_ReturnsNotFoundWithoutCallingStorage()
  {
    RenditionResult result = await CreateReader().OpenRenditionAsync(Identity.FromGuid(Guid.NewGuid()), RenditionKind.Page, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<RenditionResult.NotFound>(result);
    _storage.Verify(s => s.OpenBlobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void Constructor_NullDependency_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => new BundleReader(null!, _sheets.Object, _sourceFiles.Object, _renditionRequests.Object, _storage.Object));
    Assert.Throws<ArgumentNullException>(() => new BundleReader(_bundles.Object, null!, _sourceFiles.Object, _renditionRequests.Object, _storage.Object));
    Assert.Throws<ArgumentNullException>(() => new BundleReader(_bundles.Object, _sheets.Object, null!, _renditionRequests.Object, _storage.Object));
    Assert.Throws<ArgumentNullException>(() => new BundleReader(_bundles.Object, _sheets.Object, _sourceFiles.Object, null!, _storage.Object));
    Assert.Throws<ArgumentNullException>(() => new BundleReader(_bundles.Object, _sheets.Object, _sourceFiles.Object, _renditionRequests.Object, null!));
  }

  private BundleReader CreateReader() => new(_bundles.Object, _sheets.Object, _sourceFiles.Object, _renditionRequests.Object, _storage.Object);

  private void SetupSourceFile(int pageCount, bool ready)
  {
    SourceFile file = SourceFile.CreateOriginal(_sourceFileId, "blob-1", "Synthetic.pdf", ContentTypes.Pdf, 100, new string('a', SourceFile.ContentHashLength));
    file.MarkSplit(pageCount);
    if (ready)
    {
      file.MarkReady();
    }

    _sourceFiles.Setup(s => s.GetByIdAsync(_sourceFileId, It.IsAny<CancellationToken>())).ReturnsAsync(file);
  }

  private Bundle SetupBundle(string[] aclTokens)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, UploadedAt, Uploader);
    bundle.SetAllowedAccessTokens(aclTokens);
    _bundles.Setup(b => b.GetByIdAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync(bundle);
    return bundle;
  }

  private Sheet CreateSheet(Bundle bundle, long position, int sourceIndex = 0) =>
    Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, _sourceFileId, sourceIndex, UploadedAt, Uploader);

  private Sheet SetupSheet(Bundle bundle, long position, int sourceIndex = 0)
  {
    Sheet sheet = CreateSheet(bundle, position, sourceIndex);
    _sheets.Setup(s => s.GetByIdAsync(sheet.Id, It.IsAny<CancellationToken>())).ReturnsAsync(sheet);
    return sheet;
  }

  private StoredBlob SetupBlob(string blobKey)
  {
    StoredBlob blob = new(new MemoryStream([1, 2, 3]), "application/pdf", 3);
    _storage.Setup(s => s.OpenBlobAsync(blobKey, It.IsAny<CancellationToken>())).ReturnsAsync(blob);
    return blob;
  }
}