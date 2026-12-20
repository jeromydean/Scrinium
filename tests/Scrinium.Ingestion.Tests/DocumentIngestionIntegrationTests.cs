using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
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
  private const string Uploader = "alice";
  private static readonly DateTimeOffset Now = new(2026, 12, 19, 14, 0, 0, TimeSpan.Zero);

  private readonly SqliteTestDatabase _database = new();
  private readonly Mock<IStorageService> _storage = new();
  private readonly CountingDocumentNumberAllocator _numbers = new(first: 10423);
  private readonly FakeTimeProvider _time = new(Now);
  private readonly SequentialIdGenerator _ids = new();
  private readonly DocumentIngestionService _ingestionService;
  private int _blobCounter;
  private int _fileCounter;

  public DocumentIngestionIntegrationTests()
  {
    _storage
      .Setup(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => $"blob-{Interlocked.Increment(ref _blobCounter)}");

    _ingestionService = CreateService(new MockDocumentSplitter());
  }

  private ScriniumDbContext Db => _database.Context;

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_EveryPageBecomesASheetAtSparsePositions()
  {
    Identity bundleId = await IngestAsync("test.pdf", null, CallerTokens);

    List<Sheet> sheets = await Db.Sheets.OrderBy(s => s.Position).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([SheetPositions.First, SheetPositions.First + SheetPositions.Step], sheets.Select(s => s.Position));
    Assert.Equal([0, 1], sheets.Select(s => s.SourceIndex));
    Assert.All(sheets, s => Assert.Equal(bundleId, s.BundleId));
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_GetsTheAllocatorsNextNumberTheUploaderAndTheUploadTime()
  {
    Identity bundleId = await IngestAsync("test.pdf", null, CallerTokens);

    Bundle bundle = await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(bundleId, bundle.Id);
    Assert.Equal((10423L, Uploader, Now, Now), (bundle.DocumentNumber, bundle.CreatedBy, bundle.CreatedAt, bundle.UpdatedAt));
    Assert.Equal(1, _numbers.Allocated);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_TakesEveryIdFromTheGeneratorInCreationOrder()
  {
    Identity bundleId = await IngestAsync("test.pdf", null, CallerTokens);

    // Source file, bundle, its ACL row, its index event, then each sheet and its index event.
    Assert.Equal(SequentialIdGenerator.Expected(1), (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id);
    Assert.Equal(SequentialIdGenerator.Expected(2), bundleId);
    Assert.Equal(SequentialIdGenerator.Expected(3), (await Db.Acls.SingleAsync(TestContext.Current.CancellationToken)).Id);
    List<Sheet> sheets = await Db.Sheets.OrderBy(s => s.Position).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([SequentialIdGenerator.Expected(5), SequentialIdGenerator.Expected(7)], sheets.Select(s => s.Id));
    Dictionary<Identity, Identity> messageIdByEntity = await IndexMessageIdsBySheetAsync();
    Assert.Equal(SequentialIdGenerator.Expected(4), messageIdByEntity[bundleId]);
    Assert.Equal(SequentialIdGenerator.Expected(6), messageIdByEntity[sheets[0].Id]);
    Assert.Equal(SequentialIdGenerator.Expected(8), messageIdByEntity[sheets[1].Id]);
    Assert.Equal(8, _ids.Count);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_EveryIndexEventIsCreatedAtTheUploadTime()
  {
    await IngestAsync("test.pdf", null, CallerTokens);

    List<OutboxMessage> messages = await Db.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(MockDocumentSplitter.PageCount + 1, messages.Count);
    Assert.All(messages, m => Assert.Equal(Now.UtcDateTime, m.CreatedAt));
    List<OutboxDelivery> deliveries = await Db.OutboxDeliveries.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(deliveries, d => Assert.Equal(Now.UtcDateTime, d.CreatedAt));
  }

  [Fact]
  public async Task IngestDocumentAsync_TwoUploads_GetDifferentBundlesAndNumbers()
  {
    Identity first = await IngestAsync("a.pdf", null, CallerTokens);
    Identity second = await IngestAsync("b.pdf", null, CallerTokens);

    Assert.NotEqual(first, second);
    Assert.Equal(10423, (await Db.Bundles.SingleAsync(b => b.Id == first, TestContext.Current.CancellationToken)).DocumentNumber);
    Assert.Equal(10424, (await Db.Bundles.SingleAsync(b => b.Id == second, TestContext.Current.CancellationToken)).DocumentNumber);
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundle_KeepsItsNumberAllocatesNoneAndRecordsTheChange()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);
    _time.Advance(TimeSpan.FromHours(1));

    await IngestAsync("second.pdf", bundleId, CallerTokens);

    Db.ChangeTracker.Clear();
    Bundle bundle = await Db.Bundles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((10423L, Now, Now.AddHours(1)), (bundle.DocumentNumber, bundle.CreatedAt, bundle.UpdatedAt));
    Assert.Equal(1, _numbers.Allocated);
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundle_WritesSheetEventsButNoBundleEvent()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);
    int before = await Db.OutboxMessages.CountAsync(TestContext.Current.CancellationToken);

    await IngestAsync("second.pdf", bundleId, CallerTokens);

    List<string> types = await Db.OutboxMessages.Select(m => m.Type).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(MockDocumentSplitter.PageCount, types.Count - before);
    Assert.Single(types, t => t == OutboxMessageTypes.BundleIndexed);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_EverySheetHasTheUploadTimeAndUploader()
  {
    await IngestAsync("test.pdf", null, CallerTokens);

    List<Sheet> sheets = await Db.Sheets.ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(MockDocumentSplitter.PageCount, sheets.Count);
    Assert.All(sheets, s => Assert.Equal((Now, Uploader), (s.UploadedAt, s.UploadedBy)));
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundle_AppendedSheetsGetTheirOwnUploadFacts()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);
    _time.Advance(TimeSpan.FromHours(2));

    await IngestAsync("second.pdf", bundleId, CallerTokens, uploadedBy: "bob");

    Db.ChangeTracker.Clear();
    List<Sheet> sheets = await Db.Sheets.ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(2, sheets.Count(s => s.UploadedAt == Now && s.UploadedBy == Uploader));
    Assert.Equal(2, sheets.Count(s => s.UploadedAt == Now.AddHours(2) && s.UploadedBy == "bob"));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public async Task IngestDocumentAsync_BlankUploadedBy_ThrowsArgumentExceptionAndStoresNothing(string uploadedBy)
  {
    ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() => IngestAsync("test.pdf", null, CallerTokens, uploadedBy: uploadedBy));

    Assert.Equal("uploadedBy", ex.ParamName);
    _storage.Verify(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task IngestDocumentAsync_UploadedByTooLong_ThrowsArgumentException()
  {
    string uploadedBy = new('a', Sheet.MaxUploadedByLength + 1);

    ArgumentException ex = await Assert.ThrowsAsync<ArgumentException>(() => IngestAsync("test.pdf", null, CallerTokens, uploadedBy: uploadedBy));

    Assert.Equal("uploadedBy", ex.ParamName);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_StoresTheFileOnceAsASourceFile()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 one file");

    await IngestAsync("test.pdf", null, CallerTokens, content);

    SourceFile file = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal("test.pdf", file.FileName);
    Assert.Equal(ContentTypes.Pdf, file.ContentType);
    Assert.Equal(content.Length, file.SizeBytes);
    Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), file.ContentHash);
    Assert.Equal(MockDocumentSplitter.PageCount, file.PageCount);
    Assert.False(file.IsConversion);
    Assert.All(await Db.Sheets.ToListAsync(TestContext.Current.CancellationToken), s => Assert.Equal(file.Id, s.SourceFileId));
    _storage.Verify(s => s.UploadBlobAsync(It.IsAny<Stream>(), ContentTypes.Pdf, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_PreRendersEveryPageUnderItsRenditionKey()
  {
    await IngestAsync("test.pdf", null, CallerTokens);

    Identity sourceFileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    for (int sourceIndex = 0; sourceIndex < MockDocumentSplitter.PageCount; sourceIndex++)
    {
      foreach (RenditionKind kind in Enum.GetValues<RenditionKind>())
      {
        // The viewing copy is a single-page PDF; thumbnails and previews are images.
        string expectedType = kind == RenditionKind.Page ? ContentTypes.Pdf : ContentTypes.Png;
        string key = RenditionKeys.For(sourceFileId, sourceIndex, kind);
        _storage.Verify(s => s.PutBlobAsync(key, It.IsAny<Stream>(), expectedType, It.IsAny<CancellationToken>()), Times.Once);
      }
    }
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_StoresEachPagesText()
  {
    await IngestAsync("test.pdf", null, CallerTokens);

    Identity sourceFileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(texts, t => Assert.Equal(sourceFileId, t.SourceFileId));
    Assert.Equal([0, 1], texts.Select(t => t.SourceIndex));
    Assert.Equal(
      [MockDocumentSplitter.SyntheticText(0, "test.pdf"), MockDocumentSplitter.SyntheticText(1, "test.pdf")],
      texts.Select(t => t.Text));
  }

  [Fact]
  public async Task IngestDocumentAsync_PageWithNullText_StoresNoRowForThatPage()
  {
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.SplitDocumentAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([CreatePage(null), CreatePage(string.Empty), CreatePage("Page three")]);
    DocumentIngestionService service = CreateService(splitter.Object);

    using (MemoryStream stream = new(new byte[16]))
    {
      await service.IngestDocumentAsync(stream, "scan.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken);
    }

    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([1, 2], texts.Select(t => t.SourceIndex));
    Assert.Equal([string.Empty, "Page three"], texts.Select(t => t.Text));
  }

  [Fact]
  public async Task IngestDocumentAsync_SameFileTwice_StoresNoDuplicatePageTexts()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 same text");

    await IngestAsync("a.pdf", null, CallerTokens, content);
    await IngestAsync("b.pdf", null, CallerTokens, content);

    List<PageText> texts = await Db.PageTexts.ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(MockDocumentSplitter.PageCount, texts.Count);
    Assert.All(texts, t => Assert.EndsWith("a.pdf.", t.Text, StringComparison.Ordinal));
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_StoresTheExtractedMetadataInOrder()
  {
    await IngestAsync("Invoice 7.pdf", null, CallerTokens);

    Identity sourceFileId = (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Id;
    List<SourceFileMetadata> rows = await Db.SourceFileMetadata.OrderBy(m => m.Ordinal).ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(rows, m => Assert.Equal(sourceFileId, m.SourceFileId));
    Assert.Equal([0, 1, 2, 3, 4, 5, 6], rows.Select(m => m.Ordinal));
    Assert.Equal(
      [
        ("title", "Invoice 7"),
        ("author", MockFileMetadataExtractor.Author),
        ("keyword", "synthetic"),
        ("keyword", "scrinium"),
        ("created", MockFileMetadataExtractor.Created),
        ("creator_app", MockFileMetadataExtractor.CreatorApp),
        ("synthetic", "true"),
      ],
      rows.Select(m => (m.Key, m.Value)));
  }

  [Fact]
  public async Task IngestDocumentAsync_ExtractorOutput_IsFilteredByThePolicyBeforeStoring()
  {
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(
      [
        new MetadataEntry("GPSLatitude", "52.37"),
        new MetadataEntry("Title", "  Report  "),
        new MetadataEntry("location", "Somewhere"),
        new MetadataEntry("subject", " "),
        new MetadataEntry("Page Size", "A4"),
      ]);
    DocumentIngestionService service = CreateService(new MockDocumentSplitter(), metadataExtractor: extractor.Object);

    using (MemoryStream stream = new(new byte[16]))
    {
      await service.IngestDocumentAsync(stream, "report.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken);
    }

    List<SourceFileMetadata> rows = await Db.SourceFileMetadata.OrderBy(m => m.Ordinal).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([(0, "title", "Report"), (1, "page_size", "A4")], rows.Select(m => (m.Ordinal, m.Key, m.Value)));
  }

  [Fact]
  public async Task IngestDocumentAsync_ExtractorGetsTheWholeFileAndItsFacts()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 metadata source");
    byte[]? seen = null;
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), "facts.pdf", ContentTypes.Pdf, It.IsAny<CancellationToken>()))
      .Callback((Stream stream, string _, string _, CancellationToken _) =>
      {
        using (MemoryStream copy = new())
        {
          stream.CopyTo(copy);
          seen = copy.ToArray();
        }
      })
      .ReturnsAsync([]);
    DocumentIngestionService service = CreateService(new MockDocumentSplitter(), metadataExtractor: extractor.Object);

    using (MemoryStream stream = new(content))
    {
      await service.IngestDocumentAsync(stream, "facts.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken);
    }

    Assert.Equal(content, seen);
    Assert.Equal(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_SameFileTwice_ExtractsOnceAndStoresNoDuplicateMetadata()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 same metadata");
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([new MetadataEntry("title", "first")]);
    DocumentIngestionService service = CreateService(new MockDocumentSplitter(), metadataExtractor: extractor.Object);

    foreach (string name in new[] { "a.pdf", "b.pdf" })
    {
      using (MemoryStream stream = new(content))
      {
        await service.IngestDocumentAsync(stream, name, ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken);
      }
    }

    // The call itself is the behavior: a reused file is never read for metadata again.
    extractor.Verify(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    SourceFileMetadata row = await Db.SourceFileMetadata.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal("first", row.Value);
  }

  [Fact]
  public async Task IngestDocumentAsync_ExtractorThrows_UploadSucceedsWithoutMetadata()
  {
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new InvalidDataException("corrupt metadata"));
    DocumentIngestionService service = CreateService(new MockDocumentSplitter(), metadataExtractor: extractor.Object);

    Identity bundleId;
    using (MemoryStream stream = new(new byte[16]))
    {
      bundleId = await service.IngestDocumentAsync(stream, "broken.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken);
    }

    Assert.True(await Db.Sheets.AnyAsync(s => s.BundleId == bundleId, TestContext.Current.CancellationToken));
    Assert.Equal(1, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(MockDocumentSplitter.PageCount, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_ExtractionCancelled_RollsBackAndStoresNothing()
  {
    Mock<IFileMetadataExtractor> extractor = new();
    extractor
      .Setup(e => e.ExtractAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new OperationCanceledException());
    DocumentIngestionService service = CreateService(new MockDocumentSplitter(), metadataExtractor: extractor.Object);

    using (MemoryStream stream = new(new byte[16]))
    {
      await Assert.ThrowsAsync<OperationCanceledException>(() => service.IngestDocumentAsync(stream, "cancelled.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken));
    }

    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_WritesCallerTokensToTheBundle()
  {
    Identity bundleId = await IngestAsync("test.pdf", null, ["user_alice", "role_admin", "user_alice"]);

    List<Acl> acls = await Db.Acls.ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(acls, a => Assert.Equal(bundleId, a.ResourceId));
    Assert.Equal(["role_admin", "user_alice"], acls.Select(a => a.PrincipalToken).Order());
  }

  [Fact]
  public async Task IngestDocumentAsync_NewBundle_WritesOneEventPerSheetAndOneForTheBundle()
  {
    Identity bundleId = await IngestAsync("test.pdf", null, CallerTokens);

    List<OutboxMessage> messages = await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken);
    List<Identity> sheetIds = await Db.Sheets.Select(s => s.Id).ToListAsync(TestContext.Current.CancellationToken);
    OutboxMessage bundleEvent = Assert.Single(messages, m => m.Type == OutboxMessageTypes.BundleIndexed);
    Assert.Equal(OutboxPayload.ForEntity(bundleId), bundleEvent.Payload);
    List<string> sheetPayloads = messages.Where(m => m.Type == OutboxMessageTypes.SheetIndexed).Select(m => m.Payload).ToList();
    Assert.Equal(sheetIds.Select(id => OutboxPayload.ForSheet(id, bundleId)).Order(), sheetPayloads.Order());
  }

  [Fact]
  public async Task IngestDocumentAsync_FileNameWithQuotes_ProducesValidPayloads()
  {
    await IngestAsync("evil\"name\\\".pdf", null, CallerTokens);

    List<OutboxMessage> messages = await Db.OutboxMessages.ToListAsync(TestContext.Current.CancellationToken);
    Assert.All(messages, m => Assert.True(m.Type == OutboxMessageTypes.BundleIndexed
      ? OutboxPayload.TryReadEntityId(m.Payload, out _)
      : OutboxPayload.TryReadSheet(m.Payload, out _)));
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundleWithAccess_AppendsEveryPageAfterTheLastSheet()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);

    Identity result = await IngestAsync("second.pdf", bundleId, ["role_other", "user_alice"]);

    Assert.Equal(bundleId, result);
    Identity secondFileId = (await Db.SourceFiles.SingleAsync(f => f.FileName == "second.pdf", TestContext.Current.CancellationToken)).Id;
    List<Sheet> appended = await Db.Sheets.Where(s => s.SourceFileId == secondFileId).OrderBy(s => s.Position).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal([3 * SheetPositions.Step, 4 * SheetPositions.Step], appended.Select(s => s.Position));
    Assert.Equal([0, 1], appended.Select(s => s.SourceIndex));
    Assert.All(appended, s => Assert.Equal(bundleId, s.BundleId));
    Assert.Single(await Db.Bundles.ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundle_AddsNoAclRows()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);
    int aclCount = await Db.Acls.CountAsync(TestContext.Current.CancellationToken);

    await IngestAsync("second.pdf", bundleId, CallerTokens);

    Assert.Equal(aclCount, await Db.Acls.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_SameFileTwice_ReusesTheStoredSourceFile()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 same content");

    Identity firstBundle = await IngestAsync("a.pdf", null, CallerTokens, content);
    Identity secondBundle = await IngestAsync("b.pdf", null, ["user_bob"], content);

    Assert.NotEqual(firstBundle, secondBundle);
    SourceFile file = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(4, await Db.Sheets.CountAsync(s => s.SourceFileId == file.Id, TestContext.Current.CancellationToken));
    _storage.Verify(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task IngestDocumentAsync_NonSeekableStream_IsBufferedAndIngested()
  {
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 streamed");

    using (NonSeekableStream stream = new(content))
    {
      await _ingestionService.IngestDocumentAsync(stream, "streamed.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken);
    }

    SourceFile file = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal(content.Length, file.SizeBytes);
    Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), file.ContentHash);
  }

  [Fact]
  public async Task IngestDocumentAsync_ExistingBundleWithoutAccess_ThrowsAndAddsNothing()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);

    await Assert.ThrowsAsync<UnauthorizedAccessException>(() => IngestAsync("second.pdf", bundleId, ["user_mallory"]));

    Db.ChangeTracker.Clear();
    Assert.Equal(2, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(1, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_UnknownBundle_ThrowsKeyNotFoundException()
  {
    await Assert.ThrowsAsync<KeyNotFoundException>(() => IngestAsync("test.pdf", Identity.FromGuid(Guid.NewGuid()), CallerTokens));

    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_BundleIdIsASheetId_ThrowsKeyNotFoundException()
  {
    Identity bundleId = await IngestAsync("first.pdf", null, CallerTokens);
    Identity sheetId = (await Db.Sheets.FirstAsync(s => s.BundleId == bundleId, TestContext.Current.CancellationToken)).Id;

    await Assert.ThrowsAsync<KeyNotFoundException>(() => IngestAsync("second.pdf", sheetId, CallerTokens));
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
      await Assert.ThrowsAsync<ArgumentException>(() => _ingestionService.IngestDocumentAsync(stream, "big.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task IngestDocumentAsync_SplitterFindsNoPages_ThrowsAndDeletesTheUploadedFile()
  {
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.SplitDocumentAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([]);
    DocumentIngestionService service = CreateService(splitter.Object);

    using (MemoryStream stream = new(new byte[16]))
    {
      await Assert.ThrowsAsync<InvalidOperationException>(() => service.IngestDocumentAsync(stream, "empty.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken));
    }

    _storage.Verify(s => s.DeleteBlobAsync("blob-1", It.IsAny<CancellationToken>()), Times.Once);
    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IngestDocumentAsync_StorageFails_RollsBackAndDeletesUploadedBlobs()
  {
    Mock<IStorageService> storage = new();
    storage
      .Setup(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync("blob-original");
    storage
      .SetupSequence(s => s.PutBlobAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Returns(Task.CompletedTask)
      .ThrowsAsync(new HttpRequestException("storage down"));
    DocumentIngestionService service = CreateService(new MockDocumentSplitter(), storage.Object);

    using (MemoryStream stream = new(new byte[16]))
    {
      await Assert.ThrowsAsync<HttpRequestException>(() => service.IngestDocumentAsync(stream, "test.pdf", ContentTypes.Pdf, null, CallerTokens, Uploader, TestContext.Current.CancellationToken));
    }

    // The original, the rendition that was stored, and the one whose PUT failed part-way.
    storage.Verify(s => s.DeleteBlobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
    storage.Verify(s => s.DeleteBlobAsync("blob-original", It.IsAny<CancellationToken>()), Times.Once);
    Db.ChangeTracker.Clear();
    Assert.Equal(0, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.Sheets.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(0, await Db.OutboxMessages.CountAsync(TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private async Task<Identity> IngestAsync(string fileName, Identity? bundleId, string[] tokens, byte[]? content = null, string uploadedBy = Uploader)
  {
    // Different content per call by default, so uploads are not de-duplicated by accident.
    content ??= Encoding.UTF8.GetBytes("%PDF-1.4 file " + Interlocked.Increment(ref _fileCounter));
    using (MemoryStream stream = new(content))
    {
      return await _ingestionService.IngestDocumentAsync(stream, fileName, ContentTypes.Pdf, bundleId, tokens, uploadedBy);
    }
  }

  private async Task<Dictionary<Identity, Identity>> IndexMessageIdsBySheetAsync()
  {
    List<OutboxMessage> messages = await Db.OutboxMessages.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    return messages.ToDictionary(
      EntityIdOf,
      m => m.Id);
  }

  private static PageRenditions CreatePage(string? text) =>
    new(
      ".png",
      _ => Task.FromResult<Stream>(new MemoryStream([1])),
      _ => Task.FromResult<Stream>(new MemoryStream([2])),
      _ => Task.FromResult<Stream>(new MemoryStream([3])),
      text);

  private DocumentIngestionService CreateService(IDocumentSplitter splitter, IStorageService? storage = null, IFileMetadataExtractor? metadataExtractor = null)
  {
    AclRepository aclRepository = new(Db, _ids);
    return new DocumentIngestionService(
      Db,
      storage ?? _storage.Object,
      new BundleRepository(Db),
      new SheetRepository(Db),
      new SourceFileRepository(Db),
      new OutboxRepository(Db, _ids, _time),
      aclRepository,
      splitter,
      metadataExtractor ?? new MockFileMetadataExtractor(),
      _numbers,
      _ids,
      _time,
      NullLogger<DocumentIngestionService>.Instance);
  }

  private static Identity EntityIdOf(OutboxMessage message) =>
    OutboxPayload.TryReadEntityId(message.Payload, out Identity? id) && id is not null
      ? id
      : throw new InvalidOperationException("The outbox payload names no entity.");
}