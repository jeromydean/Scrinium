using Moq;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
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
  private static readonly Identity Uploader = TestPrincipals.Alice;
  private long _lastNumber = 10422;

  [Fact]
  public async Task GetSheetsAsync_VisibleBundle_ReturnsItsSheetsInPositionOrderWithDocumentNumber()
  {
    Bundle bundle = SetupBundle(BundleAcl);
    Sheet first = CreateSheet(bundle, 1024);
    Sheet second = CreateSheet(bundle, 5000);
    _sheets.Setup(s => s.GetIdsInBundleAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync([first.Id, second.Id]);

    BundleSheetsResult result = await CreateReader().GetSheetsAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken);

    BundleSheetsResult.Found found = Assert.IsType<BundleSheetsResult.Found>(result);
    Assert.Equal(bundle.Id, found.Bundle.BundleId);
    Assert.Equal(10423, found.Bundle.DocumentNumber);
    Assert.Equal([first.Id, second.Id], found.Bundle.SheetIds);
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
    _sheets.Verify(s => s.GetIdsInBundleAsync(It.IsAny<Identity>(), It.IsAny<CancellationToken>()), Times.Never);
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

  [Fact]
  public async Task GetDetailsAsync_VisibleBundleOfTwoFiles_ReturnsFactsFilesTextCountsAndAccessCounts()
  {
    Bundle bundle = SetupBundle(["dept_finance", "g_clerk", "g_audit", "user_alice", "u_bob"]);
    SourceFile second = CreateFile("Second.pdf", pageCount: 1);
    SourceFile first = CreateFile("First.pdf", pageCount: 2);
    SetupFiles(first, second);
    _sheets.Setup(s => s.GetTextSourcesInBundleAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync(
    [
      new SheetTextSource(first.Id, PageTextSource.TextLayer),
      new SheetTextSource(first.Id, PageTextSource.Ocr),
      new SheetTextSource(second.Id, null),
    ]);
    SetupMetadata(first, ("author", "Someone"), ("title", "Lease agreement"));

    BundleDetails? details = await CreateReader().GetDetailsAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.NotNull(details);
    Assert.Equal((bundle.Id, 10423L, UploadedAt, Uploader, 3), (details.BundleId, details.DocumentNumber, details.CreatedAt, details.CreatedBy, details.PageCount));
    Assert.Equal(("Lease agreement", "Lease agreement"), (details.FileTitle, details.DisplayTitle));
    Assert.Equal(["First.pdf", "Second.pdf"], details.Files.Select(f => f.FileName));
    Assert.Equal(new BundleFile(first.Id, "First.pdf", ContentTypes.Pdf, 100, 2), details.Files[0]);
    Assert.Equal(new PageTextCounts(1, 1, 1), details.Text);
    Assert.Equal(new Core.Security.AccessSummary(People: 1, Groups: 2, Roles: 0, Other: 2), details.Access);
  }

  [Fact]
  public async Task GetDetailsAsync_FileWithoutTitle_FallsBackToNumberAndFileName()
  {
    Bundle bundle = SetupBundle(BundleAcl);
    SourceFile file = CreateFile("Invoice.pdf", pageCount: 1);
    SetupFiles(file);
    _sheets.Setup(s => s.GetTextSourcesInBundleAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync([new SheetTextSource(file.Id, PageTextSource.TextLayer)]);
    SetupMetadata(file, ("author", "Someone"));

    BundleDetails? details = await CreateReader().GetDetailsAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.NotNull(details);
    Assert.Null(details.FileTitle);
    Assert.Equal("Document 10423 · Invoice.pdf", details.DisplayTitle);
  }

  [Fact]
  public async Task GetDetailsAsync_ConvertedFile_DescribesTheOriginalWithTheConversionsPageCount()
  {
    Bundle bundle = SetupBundle(BundleAcl);
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-docx", "Letter.docx", ContentTypes.Docx, 900, NewHash(), pageCount: null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-pdf", 300, NewHash(), 4);
    SetupFiles(original, conversion);
    _sheets.Setup(s => s.GetTextSourcesInBundleAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync([new SheetTextSource(conversion.Id, PageTextSource.TextLayer)]);
    SetupMetadata(original, ("title", "Letter"));

    BundleDetails? details = await CreateReader().GetDetailsAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.NotNull(details);
    Assert.Equal(new BundleFile(original.Id, "Letter.docx", ContentTypes.Docx, 900, 4), Assert.Single(details.Files));
    Assert.Equal("Letter", details.FileTitle);
  }

  [Fact]
  public async Task GetDetailsAsync_BundleSharesNoTokenWithCaller_ReturnsNullWithoutLoadingSheets()
  {
    Bundle bundle = SetupBundle(OtherAcl);

    BundleDetails? details = await CreateReader().GetDetailsAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.Null(details);
    _sheets.Verify(s => s.GetTextSourcesInBundleAsync(It.IsAny<Identity>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetMetadataAsync_TwoFilesAndAConversion_GroupsByOriginalInPageOrderWithStoredOrder()
  {
    Bundle bundle = SetupBundle(BundleAcl);
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-docx", "Letter.docx", ContentTypes.Docx, 900, NewHash(), pageCount: null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-pdf", 300, NewHash(), 1);
    SourceFile pdf = CreateFile("Scan.pdf", pageCount: 1);
    SetupFiles(conversion, pdf);
    _sourceFiles.Setup(f => f.GetByIdsAsync(It.Is<IReadOnlyCollection<Identity>>(ids => ids.Count == 1 && ids.Contains(original.Id)), It.IsAny<CancellationToken>())).ReturnsAsync([original]);
    _sheets.Setup(s => s.GetTextSourcesInBundleAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync(
      [new SheetTextSource(conversion.Id, null), new SheetTextSource(pdf.Id, null)]);
    _sourceFiles
      .Setup(f => f.GetMetadataForFilesAsync(It.IsAny<IReadOnlyCollection<Identity>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new Dictionary<Identity, IReadOnlyList<SourceFileMetadata>>
      {
        [original.Id] = [SourceFileMetadata.Create(original.Id, 1, "keyword", "b"), SourceFileMetadata.Create(original.Id, 0, "keyword", "a")],
      });

    IReadOnlyList<BundleFileMetadata>? files = await CreateReader().GetMetadataAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.NotNull(files);
    Assert.Collection(
      files,
      f =>
      {
        Assert.Equal((original.Id, "Letter.docx"), (f.SourceFileId, f.FileName));
        Assert.Equal([new MetadataEntry("keyword", "a"), new MetadataEntry("keyword", "b")], f.Entries);
      },
      f =>
      {
        Assert.Equal((pdf.Id, "Scan.pdf"), (f.SourceFileId, f.FileName));
        Assert.Empty(f.Entries);
      });
  }

  [Fact]
  public async Task GetMetadataAsync_BundleSharesNoTokenWithCaller_ReturnsNull()
  {
    Bundle bundle = SetupBundle(OtherAcl);

    Assert.Null(await CreateReader().GetMetadataAsync(bundle.Id, CallerTokens, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData("Typed words", PageTextSource.TextLayer)]
  [InlineData("Scanned words", PageTextSource.Ocr)]
  [InlineData(null, null)]
  public async Task GetSheetTextAsync_VisibleSheet_ReturnsItsTextAndSource(string? text, PageTextSource? source)
  {
    Sheet sheet = SetupSheet(SetupBundle(BundleAcl), 1024);
    sheet.SetPageText(text, source);

    SheetText? result = await CreateReader().GetSheetTextAsync(sheet.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.Equal(new SheetText(sheet.Id, text, source), result);
  }

  [Fact]
  public async Task GetSheetTextAsync_SheetOfABundleWithoutCallerTokensOrUnknown_ReturnsNull()
  {
    Sheet sheet = SetupSheet(SetupBundle(OtherAcl), 1024);

    Assert.Null(await CreateReader().GetSheetTextAsync(sheet.Id, CallerTokens, TestContext.Current.CancellationToken));
    Assert.Null(await CreateReader().GetSheetTextAsync(Identity.FromGuid(Guid.NewGuid()), CallerTokens, TestContext.Current.CancellationToken));
  }

  private static string NewHash() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

  private static SourceFile CreateFile(string name, int pageCount) =>
    SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + name, name, ContentTypes.Pdf, 100, NewHash(), pageCount);

  private void SetupFiles(params SourceFile[] files) =>
    _sourceFiles.Setup(f => f.GetByIdsAsync(It.Is<IReadOnlyCollection<Identity>>(ids => ids.All(id => files.Any(file => file.Id == id))), It.IsAny<CancellationToken>()))
      .ReturnsAsync((IReadOnlyCollection<Identity> ids, CancellationToken _) => files.Where(f => ids.Contains(f.Id)).ToList());

  private void SetupMetadata(SourceFile file, params (string Key, string Value)[] pairs) =>
    _sourceFiles
      .Setup(f => f.GetMetadataForFilesAsync(It.Is<IReadOnlyCollection<Identity>>(ids => ids.Contains(file.Id)), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new Dictionary<Identity, IReadOnlyList<SourceFileMetadata>>
      {
        [file.Id] = pairs.Select((p, i) => SourceFileMetadata.Create(file.Id, i, p.Key, p.Value)).ToList(),
      });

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
    bundle.SetAccess(AccessEntry.ForTokens(aclTokens, AccessLevel.Manage, AclSource.Person));
    _bundles.Setup(b => b.GetByIdAsync(bundle.Id, It.IsAny<CancellationToken>())).ReturnsAsync(bundle);
    return bundle;
  }

  private Sheet CreateSheet(Bundle bundle, long position, int sourceIndex = 0) =>
    Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, _sourceFileId, sourceIndex, UploadedAt, Uploader);

  private Sheet SetupSheet(Bundle bundle, long position, int sourceIndex = 0)
  {
    Sheet sheet = CreateSheet(bundle, position, sourceIndex);
    _sheets.Setup(s => s.GetByIdAsync(sheet.Id, It.IsAny<CancellationToken>())).ReturnsAsync(sheet);
    // Like the real query: the page only for tokens the bundle grants; Moq answers null for any others.
    _sheets
      .Setup(s => s.FindVisiblePageAsync(sheet.Id, It.Is<IReadOnlyCollection<string>>(tokens => PrincipalTokens.Grants(bundle.AllowedAccessTokens, tokens)), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SheetPage(bundle.Id, sheet.SourceFileId, sheet.SourceIndex));
    return sheet;
  }

  private StoredBlob SetupBlob(string blobKey)
  {
    StoredBlob blob = new(new MemoryStream([1, 2, 3]), "application/pdf", 3);
    _storage.Setup(s => s.OpenBlobAsync(blobKey, It.IsAny<CancellationToken>())).ReturnsAsync(blob);
    return blob;
  }

  [Fact]
  public async Task GetSheetTextAsync_PageWithBarcodes_ReturnsThem()
  {
    Sheet sheet = SetupSheet(SetupBundle(BundleAcl), 1024);
    PageBarcode barcode = PageBarcode.Create(sheet.SourceFileId, sheet.SourceIndex, 0, BarcodeType.Code128, "INV-1", new BarcodeCorners(new(0.1, 0.1), new(0.3, 0.1), new(0.3, 0.2), new(0.1, 0.2)));
    sheet.SetBarcodes([barcode]);

    SheetText? result = await CreateReader().GetSheetTextAsync(sheet.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.Same(barcode, Assert.Single(result?.Barcodes ?? []));
  }
}