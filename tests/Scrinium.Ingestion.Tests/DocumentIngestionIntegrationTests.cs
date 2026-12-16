using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Ingestion.Tests;

public sealed class DocumentIngestionIntegrationTests : IDisposable
{
  private static readonly string[] CallerTokens = ["user_alice"];

  private readonly SqliteTestDatabase _database = new();
  private readonly Mock<IStorageService> _storage = new();
  private readonly DocumentIngestionService _ingestionService;
  private int _blobCounter;

  public DocumentIngestionIntegrationTests()
  {
    _storage
      .Setup(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => $"blob-{Interlocked.Increment(ref _blobCounter)}");

    _ingestionService = CreateService(new MockDocumentSplitter());
  }

  private ScriniumDbContext Db => _database.Context;

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_CreatesBundleAndSheetsInSequence()
  {
    Identity bundleId = await IngestAsync("test.pdf", null, CallerTokens);

    Bundle? bundle = await Db.Bundles.SingleOrDefaultAsync(b => b.Id == bundleId);
    Assert.NotNull(bundle);
    Assert.Equal("test.pdf", bundle.Name);

    List<Sheet> sheets = await Db.Sheets.Where(s => s.BundleId == bundleId).OrderBy(s => s.SequenceNumber).ToListAsync();
    Assert.Collection(
      sheets,
      s => Assert.Equal(1, s.SequenceNumber),
      s => Assert.Equal(2, s.SequenceNumber));
    Assert.All(sheets, s =>
    {
      Assert.NotNull(s.BlobKey);
      Assert.NotNull(s.PreviewBlobKey);
      Assert.NotNull(s.ThumbnailBlobKey);
      Assert.Equal(bundleId, s.OriginalBundleId);
    });
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_WritesCallerTokensToBundleAndSheetAcls()
  {
    Identity bundleId = await IngestAsync("test.pdf", null, ["user_alice", "role_admin", "user_alice"]);

    List<Identity> sheetIds = await Db.Sheets.Where(s => s.BundleId == bundleId).Select(s => s.Id).ToListAsync();
    foreach (Identity resourceId in sheetIds.Append(bundleId))
    {
      List<string> tokens = await Db.Acls.Where(a => a.ResourceId == resourceId).Select(a => a.PrincipalToken).OrderBy(t => t).ToListAsync();
      Assert.Equal(["role_admin", "user_alice"], tokens);
    }
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_WritesOutboxMessagesTheWorkerHandles()
  {
    Identity bundleId = await IngestAsync("test.pdf", null, CallerTokens);

    List<OutboxMessage> messages = await Db.OutboxMessages.ToListAsync();
    Assert.Single(messages, m => m.Type == OutboxMessageTypes.BundleIndexed);
    Assert.Equal(2, messages.Count(m => m.Type == OutboxMessageTypes.SheetIndexed));

    OutboxMessage bundleMessage = messages.Single(m => m.Type == OutboxMessageTypes.BundleIndexed);
    Assert.True(OutboxPayload.TryReadEntityId(bundleMessage.Payload, out Identity? payloadId));
    Assert.Equal(bundleId, payloadId);
  }

  [Fact]
  public async Task IngestDocumentAsync_FileNameWithQuotes_ProducesValidPayloads()
  {
    await IngestAsync("evil\"name\\\".pdf", null, CallerTokens);

    List<OutboxMessage> messages = await Db.OutboxMessages.ToListAsync();
    Assert.All(messages, m => Assert.True(OutboxPayload.TryReadEntityId(m.Payload, out _)));
  }

  [Fact]
  public async Task IngestDocumentAsync_PdfPages_UploadsWithPdfContentType()
  {
    await IngestAsync("test.pdf", null, CallerTokens);

    // 2 pages x (high-res, preview, thumbnail)
    _storage.Verify(
      s => s.UploadBlobAsync(It.IsAny<Stream>(), ContentTypes.Pdf, It.IsAny<CancellationToken>()),
      Times.Exactly(6));
  }

  [Fact]
  public async Task IngestDocumentAsync_LongFileName_TruncatesBundleName()
  {
    string longName = new string('a', Bundle.MaxNameLength + 50) + ".pdf";

    Identity bundleId = await IngestAsync(longName, null, CallerTokens);

    Bundle bundle = await Db.Bundles.SingleAsync(b => b.Id == bundleId);
    Assert.Equal(Bundle.MaxNameLength, bundle.Name.Length);
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundleWithAccess_ContinuesSequenceNumbers()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);

    Identity result = await IngestAsync("second.pdf", bundleId, ["role_other", "user_alice"]);

    Assert.Equal(bundleId, result);
    List<int> sequence = await Db.Sheets.Where(s => s.BundleId == bundleId).OrderBy(s => s.SequenceNumber).Select(s => s.SequenceNumber).ToListAsync();
    Assert.Equal([1, 2, 3, 4], sequence);
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundleWithoutAccess_ThrowsAndAddsNothing()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IngestAsync("second.pdf", bundleId, ["user_mallory"]));

    Assert.Equal(2, await Db.Sheets.CountAsync());
  }

  [Fact]
  public async Task IngestDocumentAsync_UnknownBundle_ThrowsKeyNotFoundException()
  {
    await Assert.ThrowsAsync<KeyNotFoundException>(() => IngestAsync("test.pdf", Identity.New(), CallerTokens));

    Assert.Equal(0, await Db.Bundles.CountAsync());
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ,  ")]
  public async Task IngestDocumentAsync_NoUsableTokens_ThrowsArgumentException(string commaSeparatedTokens)
  {
    string[] tokens = commaSeparatedTokens.Length == 0 ? [] : commaSeparatedTokens.Split(',');

    ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() => IngestAsync("test.pdf", null, tokens));

    Assert.Equal("tokens", ex.ParamName);
  }

  [Fact]
  public async Task IngestDocumentAsync_FileTooLarge_ThrowsArgumentException()
  {
    using (LengthOnlyStream stream = new(UploadValidator.MaxFileSizeBytes + 1))
    {
      await Assert.ThrowsAsync<ArgumentException>(() => _ingestionService.IngestDocumentAsync(stream, "big.pdf", null, CallerTokens));
    }
  }

  [Fact]
  public async Task IngestDocumentAsync_StorageFails_RollsBackAndDeletesUploadedBlobs()
  {
    Mock<IStorageService> storage = new();
    storage
      .SetupSequence(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync("blob-a")
      .ReturnsAsync("blob-b")
      .ThrowsAsync(new HttpRequestException("storage down"));
    DocumentIngestionService service = CreateService(new MockDocumentSplitter(), storage.Object);

    using (MemoryStream stream = new(new byte[16]))
    {
      await Assert.ThrowsAsync<HttpRequestException>(() => service.IngestDocumentAsync(stream, "test.pdf", null, CallerTokens));
    }

    storage.Verify(s => s.DeleteBlobAsync("blob-a", It.IsAny<CancellationToken>()), Times.Once);
    storage.Verify(s => s.DeleteBlobAsync("blob-b", It.IsAny<CancellationToken>()), Times.Once);
    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.Bundles.CountAsync());
    Assert.Equal(0, await Db.OutboxMessages.CountAsync());
  }

  public void Dispose() => _database.Dispose();

  private async Task<Identity> IngestAsync(string fileName, Identity? bundleId, string[] tokens)
  {
    using (MemoryStream stream = new(new byte[1024]))
    {
      return await _ingestionService.IngestDocumentAsync(stream, fileName, bundleId, tokens);
    }
  }

  private DocumentIngestionService CreateService(IDocumentSplitter splitter, IStorageService? storage = null)
  {
    AclRepository aclRepository = new(Db);
    return new DocumentIngestionService(
      Db,
      storage ?? _storage.Object,
      new BundleRepository(Db, aclRepository),
      new SheetRepository(Db, aclRepository),
      new OutboxRepository(Db),
      aclRepository,
      splitter,
      NullLogger<DocumentIngestionService>.Instance);
  }
}