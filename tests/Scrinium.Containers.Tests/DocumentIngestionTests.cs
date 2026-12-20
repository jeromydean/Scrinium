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
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services;
using Scrinium.Ingestion;

namespace Scrinium.Containers.Tests;

// The whole ingestion transaction on PostgreSQL, with the document number from the real sequence.
// Storage is faked; the SQLite DocumentIngestionIntegrationTests cover the ingestion rules.
public sealed class DocumentIngestionTests
{
  private static readonly string[] Tokens = ["user_test-a", "role_test"];
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private const string LastNumberSql = """
    SELECT last_value FROM "DocumentNumbers"
    """;

  private readonly PostgresFixture _postgres;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly Mock<IStorageService> _storage = new();
  private int _blobCounter;

  public DocumentIngestionTests(PostgresFixture postgres)
  {
    _postgres = postgres;
    _storage
      .Setup(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => "blob-" + Interlocked.Increment(ref _blobCounter));
  }

  [ContainerFact]
  public async Task IngestDocumentAsync_NewBundle_StoresBundleSheetsSourceFileAclAndOutboxWithTheSequencesNumber()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    Identity bundleId = await IngestAsync(database, null, "Synthetic Document 1.pdf", ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Bundle bundle = await context.Bundles.AsNoTracking().SingleAsync(b => b.Id == bundleId, ct);
      Assert.Equal(await PostgresScalar.QueryAsync(database, LastNumberSql, ct), bundle.DocumentNumber);
      Assert.Equal(("test-uploader", Now), (bundle.CreatedBy, bundle.CreatedAt));

      List<Sheet> sheets = await context.Sheets.AsNoTracking().Where(s => s.BundleId == bundleId).OrderBy(s => s.Position).ToListAsync(ct);
      Assert.Equal(MockDocumentSplitter.PageCount, sheets.Count);
      Assert.Equal(Enumerable.Range(1, MockDocumentSplitter.PageCount).Select(i => i * SheetPositions.Step), sheets.Select(s => s.Position));
      Assert.Equal(Enumerable.Range(0, MockDocumentSplitter.PageCount), sheets.Select(s => s.SourceIndex));

      SourceFile source = await context.SourceFiles.AsNoTracking().SingleAsync(f => f.Id == sheets[0].SourceFileId, ct);
      Assert.Equal("Synthetic Document 1.pdf", source.FileName);
      Assert.Equal(MockDocumentSplitter.PageCount, source.PageCount);

      List<string> aclTokens = await context.Acls.AsNoTracking().Where(a => a.ResourceId == bundleId).Select(a => a.PrincipalToken).ToListAsync(ct);
      Assert.Equal(Tokens.Order(), aclTokens.Order());

      List<Identity> sheetIds = sheets.Select(s => s.Id).ToList();
      List<OutboxMessage> messages = await context.OutboxMessages.AsNoTracking().Include(m => m.Deliveries).ToListAsync(ct);
      List<OutboxMessage> sheetMessages = messages
        .Where(m => OutboxPayload.TryReadSheet(m.Payload, out SheetDocumentKey? key) && key is not null && sheetIds.Contains(key.SheetId))
        .ToList();
      Assert.Equal(sheetIds.Count, sheetMessages.Count);
      Assert.All(sheetMessages, m => Assert.Equal(OutboxMessageTypes.SheetIndexed, m.Type));
      // The class's other tests add bundles to the same database; this bundle has exactly one event.
      OutboxMessage bundleMessage = Assert.Single(
        messages,
        m => m.Type == OutboxMessageTypes.BundleIndexed && OutboxPayload.TryReadEntityId(m.Payload, out Identity? id) && id == bundleId);
      Assert.All([.. sheetMessages, bundleMessage], m =>
      {
        Assert.Equal(Now.UtcDateTime, m.CreatedAt);
        Assert.Equal(OutboxSubscriptions.SearchIndexer, Assert.Single(m.Deliveries).Consumer);
      });
    }
  }

  [ContainerFact]
  public async Task IngestDocumentAsync_ConcurrentAppendsToOneBundle_AllSucceedWithDistinctPositions()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Identity bundleId = await IngestAsync(database, null, "Synthetic Document 1.pdf", ct);
    const int Appends = 4;

    // Each append uses its own connection; without the bundle row lock two of them would read the same
    // next position and one would fail on the unique (BundleId, Position) index.
    await Task.WhenAll(Enumerable.Range(0, Appends).Select(i => IngestAsync(database, bundleId, $"Synthetic Append {i}.pdf", ct)));

    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<long> positions = await context.Sheets.AsNoTracking().Where(s => s.BundleId == bundleId).OrderBy(s => s.Position).Select(s => s.Position).ToListAsync(ct);
      int expected = MockDocumentSplitter.PageCount * (Appends + 1);
      Assert.Equal(Enumerable.Range(1, expected).Select(i => i * SheetPositions.Step), positions);
    }
  }

  private async Task<Identity> IngestAsync(PostgresTestDatabase database, Identity? bundleId, string fileName, CancellationToken ct)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    using (MemoryStream file = new(Encoding.UTF8.GetBytes("%PDF-1.4 " + fileName + " " + Guid.NewGuid())))
    {
      return await CreateService(context).IngestDocumentAsync(file, fileName, ContentTypes.Pdf, bundleId, Tokens, "test-uploader", ct);
    }
  }

  private DocumentIngestionService CreateService(ScriniumDbContext context)
  {
    UuidV7IdGenerator ids = new(_time);
    AclRepository aclRepository = new(context, ids);
    return new DocumentIngestionService(
      context,
      _storage.Object,
      new BundleRepository(context),
      new SheetRepository(context),
      new SourceFileRepository(context),
      new OutboxRepository(context, ids, _time),
      aclRepository,
      new MockDocumentSplitter(),
      new MockFileMetadataExtractor(),
      new PostgresDocumentNumberAllocator(context),
      ids,
      _time,
      NullLogger<DocumentIngestionService>.Instance);
  }
}