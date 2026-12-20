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
  private static readonly string[] RootAcl = ["dept_finance"];
  private static readonly string[] OtherAcl = ["user_bob"];

  private readonly Mock<ISheetRepository> _sheets = new();
  private readonly Mock<IStorageService> _storage = new();
  private readonly Identity _sourceFileId = Identity.FromGuid(Guid.NewGuid());
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
  private const string Uploader = "alice";
  private long _lastNumber = 10422;

  [Fact]
  public async Task GetSheetsAsync_RootWithChildren_ReturnsRootThenChildrenInOrderWithDocumentNumber()
  {
    Sheet root = SetupRoot(RootAcl);
    Sheet first = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, 1, _sourceFileId, 1, UploadedAt, Uploader);
    Sheet second = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, 2, _sourceFileId, 2, UploadedAt, Uploader);
    _sheets.Setup(s => s.GetChildrenAsync(root.Id, It.IsAny<CancellationToken>())).ReturnsAsync([first, second]);

    BundleSheetsResult result = await CreateReader().GetSheetsAsync(root.Id, CallerTokens, TestContext.Current.CancellationToken);

    BundleSheetsResult.Found found = Assert.IsType<BundleSheetsResult.Found>(result);
    Assert.Equal(root.Id, found.Bundle.BundleId);
    Assert.Equal(root.DocumentNumber, found.Bundle.DocumentNumber);
    Assert.Equal(10423, found.Bundle.DocumentNumber);
    Assert.Equal([root.Id, first.Id, second.Id], found.Bundle.Sheets.Select(s => s.Id));
  }

  [Fact]
  public async Task GetSheetsAsync_OnePageBundle_ReturnsRootOnly()
  {
    Sheet root = SetupRoot(RootAcl);
    _sheets.Setup(s => s.GetChildrenAsync(root.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

    BundleSheetsResult result = await CreateReader().GetSheetsAsync(root.Id, CallerTokens, TestContext.Current.CancellationToken);

    BundleSheetsResult.Found found = Assert.IsType<BundleSheetsResult.Found>(result);
    Sheet only = Assert.Single(found.Bundle.Sheets);
    Assert.Equal(root.Id, only.Id);
  }

  [Fact]
  public async Task GetSheetsAsync_UnknownId_ReturnsNotFound()
  {
    BundleSheetsResult result = await CreateReader().GetSheetsAsync(Identity.FromGuid(Guid.NewGuid()), CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<BundleSheetsResult.NotFound>(result);
  }

  [Fact]
  public async Task GetSheetsAsync_RootSharesNoTokenWithCaller_ReturnsNotFoundWithoutLoadingChildren()
  {
    Sheet root = SetupRoot(OtherAcl);

    BundleSheetsResult result = await CreateReader().GetSheetsAsync(root.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<BundleSheetsResult.NotFound>(result);
    _sheets.Verify(s => s.GetChildrenAsync(It.IsAny<Identity>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetSheetsAsync_ChildIdWhoseRootCallerMaySee_ReturnsNotABundle()
  {
    Sheet root = SetupRoot(RootAcl);
    Sheet child = SetupChild(root, 1);

    BundleSheetsResult result = await CreateReader().GetSheetsAsync(child.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<BundleSheetsResult.NotABundle>(result);
  }

  [Fact]
  public async Task GetSheetsAsync_ChildIdWhoseRootCallerMayNotSee_ReturnsNotFound()
  {
    Sheet root = SetupRoot(OtherAcl);
    Sheet child = SetupChild(root, 1);

    BundleSheetsResult result = await CreateReader().GetSheetsAsync(child.Id, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<BundleSheetsResult.NotFound>(result);
  }

  [Fact]
  public async Task GetSheetsAsync_NullTokens_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    await Assert.ThrowsAsync<ArgumentNullException>(() => CreateReader().GetSheetsAsync(Identity.FromGuid(Guid.NewGuid()), null!, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(RenditionKind.Page)]
  [InlineData(RenditionKind.Preview)]
  [InlineData(RenditionKind.Thumbnail)]
  public async Task OpenRenditionAsync_RootSheet_OpensItsRenditionKey(RenditionKind kind)
  {
    Sheet root = SetupRoot(RootAcl);
    StoredBlob blob = SetupBlob(RenditionKeys.For(root.SourceFileId, root.SourceIndex, kind));

    RenditionResult result = await CreateReader().OpenRenditionAsync(root.Id, kind, CallerTokens, TestContext.Current.CancellationToken);

    RenditionResult.Found found = Assert.IsType<RenditionResult.Found>(result);
    Assert.Same(blob, found.Blob);
  }

  [Fact]
  public async Task OpenRenditionAsync_ChildSheet_ChecksRootAclAndOpensChildsPageKey()
  {
    Sheet root = SetupRoot(RootAcl);
    Sheet child = SetupChild(root, 1, sourceIndex: 4);
    StoredBlob blob = SetupBlob(RenditionKeys.For(_sourceFileId, 4, RenditionKind.Page));

    RenditionResult result = await CreateReader().OpenRenditionAsync(child.Id, RenditionKind.Page, CallerTokens, TestContext.Current.CancellationToken);

    RenditionResult.Found found = Assert.IsType<RenditionResult.Found>(result);
    Assert.Same(blob, found.Blob);
  }

  [Fact]
  public async Task OpenRenditionAsync_NoAccessToRoot_ReturnsNotFoundWithoutCallingStorage()
  {
    Sheet root = SetupRoot(OtherAcl);
    Sheet child = SetupChild(root, 1);

    RenditionResult rootResult = await CreateReader().OpenRenditionAsync(root.Id, RenditionKind.Page, CallerTokens, TestContext.Current.CancellationToken);
    RenditionResult childResult = await CreateReader().OpenRenditionAsync(child.Id, RenditionKind.Thumbnail, CallerTokens, TestContext.Current.CancellationToken);

    Assert.IsType<RenditionResult.NotFound>(rootResult);
    Assert.IsType<RenditionResult.NotFound>(childResult);
    _storage.Verify(s => s.OpenBlobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task OpenRenditionAsync_BlobMissing_ReturnsRenditionMissing()
  {
    Sheet root = SetupRoot(RootAcl);
    _storage.Setup(s => s.OpenBlobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((StoredBlob?)null);

    RenditionResult result = await CreateReader().OpenRenditionAsync(root.Id, RenditionKind.Preview, CallerTokens, TestContext.Current.CancellationToken);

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
    Assert.Throws<ArgumentNullException>(() => new BundleReader(null!, _storage.Object));
    Assert.Throws<ArgumentNullException>(() => new BundleReader(_sheets.Object, null!));
  }

  private BundleReader CreateReader() => new(_sheets.Object, _storage.Object);

  private Sheet SetupRoot(string[] aclTokens)
  {
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, _sourceFileId, 0, UploadedAt, Uploader);
    root.SetAllowedAccessTokens(aclTokens);
    _sheets.Setup(s => s.GetByIdAsync(root.Id, It.IsAny<CancellationToken>())).ReturnsAsync(root);
    return root;
  }

  private Sheet SetupChild(Sheet root, int sequenceNumber, int sourceIndex = 1)
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, sequenceNumber, _sourceFileId, sourceIndex, UploadedAt, Uploader);
    _sheets.Setup(s => s.GetByIdAsync(child.Id, It.IsAny<CancellationToken>())).ReturnsAsync(child);
    return child;
  }

  private StoredBlob SetupBlob(string blobKey)
  {
    StoredBlob blob = new(new MemoryStream([1, 2, 3]), "application/pdf", 3);
    _storage.Setup(s => s.OpenBlobAsync(blobKey, It.IsAny<CancellationToken>())).ReturnsAsync(blob);
    return blob;
  }
}