using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Infrastructure.Services;
using Scrinium.Infrastructure.Services.Processing;
using Scrinium.Ingestion;
using Scrinium.Ingestion.Conversion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Containers.Tests;

// The upload and the processing pipeline on PostgreSQL, with the document number from the real sequence
// and the real job claim. Storage is in memory; the SQLite DocumentIngestionIntegrationTests and
// IngestionPipelineTests cover the ingestion rules.
public sealed class DocumentIngestionTests
{
  private static readonly string[] Tokens = ["user_test-a", "role_test"];
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

  private const string LastNumberSql = """
    SELECT last_value FROM "DocumentNumbers"
    """;

  private static readonly TimeSpan CommitWait = TimeSpan.FromSeconds(10);

  private readonly PostgresFixture _postgres;
  private readonly OpenSearchFixture _openSearch;
  private readonly FakeTimeProvider _time = new(Now);
  private readonly InMemoryStorage _storage = new();

  public DocumentIngestionTests(PostgresFixture postgres, OpenSearchFixture openSearch)
  {
    _postgres = postgres;
    _openSearch = openSearch;
  }

  // POC-5 slice 5: the type and tags chosen at upload get no index message of their own; the indexer reads them
  // from the bundle when the sheets arrive.
  [ContainerFact]
  public async Task IngestDocumentAsync_TypeAndTags_AreIndexedWithTheSheetsOnceTheyArrive()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Identity type = Identity.FromGuid(Guid.NewGuid());
    Identity tag = Identity.FromGuid(Guid.NewGuid());
    await using (ScriniumDbContext context = database.CreateContext())
    {
      context.DocumentTypes.Add(DocumentType.Create(type, "Synthetic type " + type.Value.ToString("N")[..8], null, Now, TestPrincipals.Alice));
      context.Tags.Add(Tag.Create(tag, "Synthetic tag " + tag.Value.ToString("N")[..8], TagColor.Teal, null, Now, TestPrincipals.Alice));
      await context.SaveChangesAsync(ct);
    }

    IngestionAccepted accepted = await UploadAsync(database, null, "Synthetic Typed.pdf", ct, new UploadProperties(type, [tag]));
    await ProcessAllAsync(database, "worker", ct);

    OpenSearchTestIndex index = await _openSearch.IndexForAsync(GetType(), ct);
    using (HttpClient client = index.CreateClient())
    {
      await new OpenSearchIndexInitializer(client, index.Name, TimeProvider.System).EnsureSchemaAsync(ct);
      OpenSearchSearchService search = TestSearchService.Create(client, index.Name);
      await using (ScriniumDbContext context = database.CreateContext())
      {
        // What SearchIndexConsumer does for the sheets' SheetIndexed messages.
        List<Identity> sheetIds = await context.Sheets.AsNoTracking().Where(s => s.BundleId == accepted.BundleId).Select(s => s.Id).ToListAsync(ct);
        IReadOnlyList<Sheet> sheets = await new SheetRepository(context).GetByIdsAsync(sheetIds, ct);
        Dictionary<Identity, Bundle> bundles = (await new BundleRepository(context).GetByIdsAsync([accepted.BundleId], ct)).ToDictionary(b => b.Id);
        SheetIndexEntries built = await new SheetIndexEntryBuilder(new SourceFileRepository(context), new SheetRepository(context)).BuildAsync([.. sheets], bundles, ct);
        Assert.Empty(built.Problems);
        await search.UpdateAsync(new SearchIndexBatch([.. built.Entries.Values], [], []), ct);
      }

      SheetSearchRequest request = new("synthetic", 0, 20, new SheetSearchFilters { DocumentTypeIds = [type.Value], TagIds = [tag.Value] });
      SheetSearchResult result = SheetSearchResult.Empty;
      bool found = await Poll.UntilAsync(
        async () =>
        {
          result = await search.SearchSheetsAsync(request, Tokens, ct);
          return result.Total == 1;
        },
        CommitWait,
        ct);

      Assert.True(found, "The upload's type and tag filters still find " + result.Total + " documents.");
      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal((accepted.BundleId, (Identity?)type), (hit.BundleId, hit.DocumentTypeId));
      Assert.Equal([tag], hit.TagIds ?? []);
    }
  }

  // POC-6 slice 4: a bundle made by an upload and an append has exactly one anchor sheet in the index, its first.
  [ContainerFact]
  public async Task IngestDocumentAsync_UploadAndAppend_IndexesExactlyOneAnchorSheetTheFirst()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Identity bundleId = await IngestAsync(database, null, "Synthetic Anchor 1.pdf", ct);
    _time.Advance(TimeSpan.FromMinutes(5));
    await IngestAsync(database, bundleId, "Synthetic Anchor 2.pdf", ct);

    OpenSearchTestIndex index = await _openSearch.IndexForAsync(GetType(), ct);
    using (HttpClient client = index.CreateClient())
    {
      await new OpenSearchIndexInitializer(client, index.Name, TimeProvider.System).EnsureSchemaAsync(ct);
      Identity firstSheet;
      await using (ScriniumDbContext context = database.CreateContext())
      {
        // What SearchIndexConsumer does for the bundle's sheets.
        List<Identity> sheetIds = await context.Sheets.AsNoTracking().Where(s => s.BundleId == bundleId).OrderBy(s => s.Position).Select(s => s.Id).ToListAsync(ct);
        Assert.Equal(2 * TwoPageSplitter.PageCount, sheetIds.Count);
        firstSheet = sheetIds[0];
        IReadOnlyList<Sheet> sheets = await new SheetRepository(context).GetByIdsAsync(sheetIds, ct);
        Dictionary<Identity, Bundle> bundles = (await new BundleRepository(context).GetByIdsAsync([bundleId], ct)).ToDictionary(b => b.Id);
        Assert.Equal(firstSheet, bundles[bundleId].AnchorSheetId);
        SheetIndexEntries built = await new SheetIndexEntryBuilder(new SourceFileRepository(context), new SheetRepository(context)).BuildAsync([.. sheets], bundles, ct);
        await TestSearchService.Create(client, index.Name).UpdateAsync(new SearchIndexBatch([.. built.Entries.Values], [], []), ct);
      }

      using (HttpResponseMessage refresh = await client.PostAsync(Uri.EscapeDataString(index.Name) + "/_refresh", null, ct))
      {
        refresh.EnsureSuccessStatusCode();
      }

      Dictionary<string, object> query = new()
      {
        ["size"] = 10,
        ["_source"] = new[] { OpenSearchFields.SheetIdField },
        ["query"] = new Dictionary<string, object>
        {
          ["bool"] = new Dictionary<string, object>
          {
            ["filter"] = new object[]
            {
              new Dictionary<string, object> { ["term"] = new Dictionary<string, object> { [OpenSearchFields.BundleIdField] = bundleId.Value.ToString() } },
              new Dictionary<string, object> { ["term"] = new Dictionary<string, object> { [OpenSearchFields.BundleAnchorField] = true } },
            },
          },
        },
      };
      using (StringContent body = new(System.Text.Json.JsonSerializer.Serialize(query), Encoding.UTF8, "application/json"))
      using (HttpResponseMessage response = await client.PostAsync(Uri.EscapeDataString(index.Name) + "/_search", body, ct))
      {
        response.EnsureSuccessStatusCode();
        using (System.Text.Json.JsonDocument json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)))
        {
          System.Text.Json.JsonElement hits = json.RootElement.GetProperty("hits").GetProperty("hits");
          System.Text.Json.JsonElement hit = Assert.Single(hits.EnumerateArray());
          Assert.Equal(firstSheet.Value.ToString(), hit.GetProperty("_source").GetProperty(OpenSearchFields.SheetIdField).GetString());
        }
      }
    }
  }

  [ContainerFact]
  public async Task IngestDocumentAsync_NewBundle_StoresBundleSheetsSourceFileAclAndOutboxWithTheSequencesNumber()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    Identity bundleId = await IngestAsync(database, null, "Synthetic Document 1.pdf", ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      Assert.All(await context.IngestionJobs.AsNoTracking().Where(j => j.BundleId == bundleId).ToListAsync(ct), j => Assert.Equal(IngestionStage.Done, j.Stage));
      Bundle bundle = await context.Bundles.AsNoTracking().SingleAsync(b => b.Id == bundleId, ct);
      Assert.Equal(await PostgresScalar.QueryAsync(database, LastNumberSql, ct), bundle.DocumentNumber);
      Assert.Equal((TestPrincipals.Alice, Now), (bundle.CreatedBy, bundle.CreatedAt));

      List<Sheet> sheets = await context.Sheets.AsNoTracking().Where(s => s.BundleId == bundleId).OrderBy(s => s.Position).ToListAsync(ct);
      Assert.Equal(TwoPageSplitter.PageCount, sheets.Count);
      Assert.Equal(Enumerable.Range(1, TwoPageSplitter.PageCount).Select(i => i * SheetPositions.Step), sheets.Select(s => s.Position));
      Assert.Equal(Enumerable.Range(0, TwoPageSplitter.PageCount), sheets.Select(s => s.SourceIndex));

      SourceFile source = await context.SourceFiles.AsNoTracking().SingleAsync(f => f.Id == sheets[0].SourceFileId, ct);
      Assert.Equal("Synthetic Document 1.pdf", source.FileName);
      Assert.Equal((SourceFileStatus.Ready, (int?)TwoPageSplitter.PageCount), (source.Status, source.PageCount));
      List<PageText> texts = await context.PageTexts.AsNoTracking().Where(t => t.SourceFileId == source.Id).OrderBy(t => t.SourceIndex).ToListAsync(ct);
      Assert.Equal(Enumerable.Range(0, TwoPageSplitter.PageCount).Select(TwoPageTextExtractor.TextOf), texts.Select(t => t.Text));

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
  public async Task ProcessNextAsync_ConcurrentAppendsToOneBundle_AllSucceedWithDistinctPositions()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Identity bundleId = await IngestAsync(database, null, "Synthetic Document 1.pdf", ct);
    const int Appends = 4;

    for (int i = 0; i < Appends; i++)
    {
      await UploadAsync(database, bundleId, $"Synthetic Append {i}.pdf", ct);
    }

    // Each worker claims jobs on its own connection; without the bundle row lock two Attach stages would
    // read the same next position and one would fail on the unique (BundleId, Position) index.
    await Task.WhenAll(Enumerable.Range(0, Appends).Select(i => ProcessAllAsync(database, $"worker-{i}", ct)));

    await using (ScriniumDbContext context = database.CreateContext())
    {
      List<long> positions = await context.Sheets.AsNoTracking().Where(s => s.BundleId == bundleId).OrderBy(s => s.Position).Select(s => s.Position).ToListAsync(ct);
      int expected = TwoPageSplitter.PageCount * (Appends + 1);
      Assert.Equal(Enumerable.Range(1, expected).Select(i => i * SheetPositions.Step), positions);
    }
  }

  private async Task<Identity> IngestAsync(PostgresTestDatabase database, Identity? bundleId, string fileName, CancellationToken ct)
  {
    IngestionAccepted accepted = await UploadAsync(database, bundleId, fileName, ct);
    await ProcessAllAsync(database, "worker", ct);
    return accepted.BundleId;
  }

  private async Task<IngestionAccepted> UploadAsync(PostgresTestDatabase database, Identity? bundleId, string fileName, CancellationToken ct, UploadProperties? properties = null)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    using (MemoryStream file = new(Encoding.UTF8.GetBytes("%PDF-1.4 " + fileName + " " + Guid.NewGuid())))
    {
      UuidV7IdGenerator ids = new(_time);
      DocumentIngestionService service = new(
        context,
        _storage,
        new BundleRepository(context),
        new SourceFileRepository(context),
        new OutboxRepository(context, ids, _time),
        new AclRepository(context, ids),
        new IngestionJobRepository(context, _time),
        new PostgresDocumentNumberAllocator(context),
        new TagRepository(context, ids, TestActors.PersonOrigin, _time),
        new AccessTagRepository(context, ids, TestActors.PersonOrigin, _time),
        new DocumentTypeRepository(context, ids, TestActors.PersonOrigin, _time),
        ids,
        TestActors.PersonOrigin,
        _time,
        NullLogger<DocumentIngestionService>.Instance);
      return await service.IngestDocumentAsync(file, fileName, ContentTypes.Pdf, bundleId, new Uploader(TestPrincipals.Alice, Tokens, AccessEntry.ForTokens(Tokens, AccessLevel.Manage, AclSource.UploadDefault)), properties ?? UploadProperties.None, ct);
    }
  }

  private async Task ProcessAllAsync(PostgresTestDatabase database, string worker, CancellationToken ct)
  {
    while (true)
    {
      await using (ScriniumDbContext context = database.CreateContext())
      {
        if (!await CreatePipeline(context).ProcessNextAsync(worker, ct))
        {
          return;
        }
      }
    }
  }

  private IngestionPipeline CreatePipeline(ScriniumDbContext context)
  {
    UuidV7IdGenerator ids = new(_time);
    IOptions<ProcessingOptions> options = Options.Create(new ProcessingOptions());
    SourceFileRepository sourceFiles = new(context);
    BundleRepository bundles = new(context);
    SheetRepository sheets = new(context);
    OutboxRepository outbox = new(context, ids, _time);
    IngestionJobRepository jobs = new(context, _time);
    return new IngestionPipeline(
      context,
      jobs,
      sourceFiles,
      // Only PDF and images are uploaded here: nothing reaches the converter.
      new ConvertStage(context, _storage, sourceFiles, jobs, new PassThroughConversionInputPreparer(), new Mock<IDocumentConverter>(MockBehavior.Strict).Object, ids, options, NullLogger<ConvertStage>.Instance),
      new SplitStage(context, _storage, sourceFiles, jobs, new TwoPageSplitter(), new RenditionUploadGate(options), options),
      new ExtractStage(context, _storage, sourceFiles, jobs, new MockFileMetadataExtractor(), new TwoPageTextExtractor(), _time, options, NullLogger<ExtractStage>.Instance),
      // Reading barcodes is RealSplitterStorageTests' job; here no page has any.
      new BarcodeStage(context, _storage, sourceFiles, jobs, NoBarcodes(), options, NullLogger<BarcodeStage>.Instance),
      // OCR is TikaOcrTests' job; here it reads nothing, so a sparse text layer is kept.
      new OcrStage(context, _storage, sourceFiles, jobs, NoOcrText(), new Mock<IPageStraightener>().Object, new TwoPageSplitter(), new OcrTextLayerWriter(), new OcrGate(options), _time, options, NullLogger<OcrStage>.Instance),
      new AttachStage(context, sourceFiles, bundles, sheets, outbox, jobs, ids, new FixedRequestOrigin(TestActors.System), _time, options),
      _time,
      options,
      NullLogger<IngestionPipeline>.Instance);
  }

  private static IPageBarcodeReader NoBarcodes()
  {
    Mock<IPageBarcodeReader> reader = new();
    reader
      .Setup(r => r.ReadAsync(It.IsAny<Stream>(), It.IsAny<IReadOnlyList<int>>(), It.IsAny<IReadOnlyCollection<BarcodeType>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([]);
    return reader.Object;
  }

  private static IPageOcr NoOcrText()
  {
    Mock<IPageOcr> ocr = new();
    ocr.Setup(o => o.RecognizeAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(OcrPage.Empty);
    return ocr.Object;
  }
}