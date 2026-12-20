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
  public async Task IngestDocumentAsync_NewBundle_StoresSheetsSourceFileAclAndOutboxWithTheSequencesNumber()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    Identity rootId;
    await using (ScriniumDbContext context = database.CreateContext())
    using (MemoryStream file = new(Encoding.UTF8.GetBytes("%PDF-1.4 Synthetic Document " + Guid.NewGuid())))
    {
      rootId = await CreateService(context).IngestDocumentAsync(file, "Synthetic Document 1.pdf", ContentTypes.Pdf, null, Tokens, "test-uploader", ct);
    }

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Sheet root = await context.Sheets.AsNoTracking().SingleAsync(s => s.Id == rootId, ct);
      List<Sheet> children = await context.Sheets.AsNoTracking().Where(s => s.ParentSheetId == rootId).OrderBy(s => s.SequenceNumber).ToListAsync(ct);
      Assert.Equal(MockDocumentSplitter.PageCount, children.Count + 1);
      Assert.Equal(Enumerable.Range(1, MockDocumentSplitter.PageCount - 1), children.Select(c => c.SequenceNumber));
      Assert.Equal(await PostgresScalar.QueryAsync(database, LastNumberSql, ct), root.DocumentNumber);

      SourceFile source = await context.SourceFiles.AsNoTracking().SingleAsync(f => f.Id == root.SourceFileId, ct);
      Assert.Equal("Synthetic Document 1.pdf", source.FileName);
      Assert.Equal(MockDocumentSplitter.PageCount, source.PageCount);

      List<string> aclTokens = await context.Acls.AsNoTracking().Where(a => a.ResourceId == rootId).Select(a => a.PrincipalToken).ToListAsync(ct);
      Assert.Equal(Tokens.Order(), aclTokens.Order());

      List<Identity> sheetIds = [rootId, .. children.Select(c => c.Id)];
      List<OutboxMessage> messages = await context.OutboxMessages.AsNoTracking().Include(m => m.Deliveries).ToListAsync(ct);
      List<OutboxMessage> mine = messages.Where(m => OutboxPayload.TryReadEntityId(m.Payload, out Identity? id) && id is not null && sheetIds.Contains(id)).ToList();
      Assert.Equal(sheetIds.Count, mine.Count);
      Assert.All(mine, m =>
      {
        Assert.Equal(OutboxMessageTypes.SheetIndexed, m.Type);
        Assert.Equal(Now.UtcDateTime, m.CreatedAt);
        Assert.Equal(OutboxSubscriptions.SearchIndexer, Assert.Single(m.Deliveries).Consumer);
      });
    }
  }

  private DocumentIngestionService CreateService(ScriniumDbContext context)
  {
    UuidV7IdGenerator ids = new(_time);
    AclRepository aclRepository = new(context, ids);
    return new DocumentIngestionService(
      context,
      _storage.Object,
      new SheetRepository(context, aclRepository),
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