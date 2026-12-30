using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Worker.Handlers;

namespace Scrinium.Containers.Tests;

// ISSUE-21: the real dispatcher and indexer over real PostgreSQL and OpenSearch. Each test has its own database (the
// dispatcher claims every pending delivery in it) and its own alias.
public sealed class SearchIndexerOutboxTests
{
  private const int ManyBundles = 100;
  private const int SheetsPerBundle = 250;

  private const string WaitingLocksSql = """
    SELECT count(*)
    FROM pg_locks
    WHERE locktype = 'advisory' AND NOT granted
      AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
    """;

  private static readonly TimeSpan LockWait = TimeSpan.FromSeconds(30);
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly PostgresFixture _postgres;
  private readonly OpenSearchFixture _openSearch;
  private PostgresTestDatabase? _database;
  private string _alias = string.Empty;

  public SearchIndexerOutboxTests(PostgresFixture postgres, OpenSearchFixture openSearch)
  {
    _postgres = postgres;
    _openSearch = openSearch;
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private PostgresTestDatabase Database => _database ?? throw new InvalidOperationException("StartAsync wasn't called.");

  // One lock per sheet took 25,000 advisory locks for this batch, more than PostgreSQL's lock table holds.
  [ContainerFact]
  public async Task DispatchBatchAsync_ManyLargeBundlesChangedAtOnce_IndexesThemAllWithoutAFailedDelivery()
  {
    using (HttpClient client = await StartAsync())
    {
      await using (ScriniumDbContext context = Database.CreateContext())
      {
        for (int i = 0; i < ManyBundles; i++)
        {
          Bundle bundle = AddBundle(context, i + 1);
          AddSheets(context, bundle.Id, SheetsPerBundle);
          context.OutboxMessages.Add(BundleIndexed(bundle.Id));
        }

        await context.SaveChangesAsync(Ct);
      }

      while (await DispatchAsync(client))
      {
      }

      await using (ScriniumDbContext context = Database.CreateContext())
      {
        List<OutboxDelivery> deliveries = await context.OutboxDeliveries.AsNoTracking().Where(d => d.Consumer == OutboxSubscriptions.SearchIndexer).ToListAsync(Ct);
        Assert.Equal(ManyBundles, deliveries.Count);
        Assert.All(deliveries, d => Assert.Equal((0, null, true), (d.Attempts, d.LastError, d.ProcessedAt is not null)));
      }

      Assert.Equal(((long)ManyBundles * SheetsPerBundle, (long)ManyBundles), await CountIndexedAsync(client));
    }
  }

  // Another holder has the old bundle while the indexer waits for it; the sheet moves in that gap, so the indexer
  // finds it in a bundle it holds no lock on.
  [ContainerFact]
  public async Task HandleBatchAsync_SheetMovesWhileWaitingForAnotherWorker_EndsUpOnlyUnderItsNewBundle()
  {
    using (HttpClient client = await StartAsync())
    {
      Identity source;
      Identity target;
      List<Sheet> sheets;
      await using (ScriniumDbContext context = Database.CreateContext())
      {
        source = AddBundle(context, 1).Id;
        target = AddBundle(context, 2).Id;
        sheets = AddSheets(context, source, 2);
        await context.SaveChangesAsync(Ct);
      }

      Identity moved = sheets[1].Id;
      await HandleAsync(client, SheetEvent(OutboxMessageTypes.SheetIndexed, moved, source), BundleIndexed(source));
      Assert.Equal((true, false), (await IsIndexedAsync(client, source, moved), await IsIndexedAsync(client, target, moved)));

      Task waiting;
      await using (ScriniumDbContext holder = Database.CreateContext())
      await using (await new PostgresIndexWriteLock(holder).AcquireAsync([source], Ct))
      {
        waiting = HandleAsync(client, SheetEvent(OutboxMessageTypes.SheetIndexed, moved, source));
        Assert.True(await Poll.UntilAsync(async () => await PostgresScalar.QueryAsync(Database, WaitingLocksSql, Ct) is long and > 0, LockWait, Ct));
        await using (ScriniumDbContext context = Database.CreateContext())
        {
          Sheet sheet = await context.Sheets.SingleAsync(s => s.Id == moved, Ct);
          sheet.MoveTo(target, SheetPositions.First);
          await context.SaveChangesAsync(Ct);
        }

        Assert.False(waiting.IsCompleted);
      }

      await waiting.WaitAsync(LockWait, Ct);
      Assert.Equal((false, false), (await IsIndexedAsync(client, source, moved), await IsIndexedAsync(client, target, moved)));

      // The events the move wrote.
      await HandleAsync(client, SheetEvent(OutboxMessageTypes.SheetRemoved, moved, source), SheetEvent(OutboxMessageTypes.SheetIndexed, moved, target));
      Assert.Equal((false, true), (await IsIndexedAsync(client, source, moved), await IsIndexedAsync(client, target, moved)));
      Assert.Equal((2, 2), await CountIndexedAsync(client));
    }
  }

  private static OutboxMessage SheetEvent(string type, Identity sheetId, Identity bundleId) =>
    new(Identity.FromGuid(Guid.NewGuid()), type, OutboxPayload.ForSheet(sheetId, bundleId), UploadedAt.UtcDateTime, TestActors.System, UploadedAt);

  private async Task HandleAsync(HttpClient client, params OutboxMessage[] messages)
  {
    await using (ScriniumDbContext context = Database.CreateContext())
    {
      Assert.All(await CreateConsumer(context, client).HandleBatchAsync(messages, Ct), o => Assert.Equal(DeliveryResult.Succeeded, o.Result));
    }
  }

  // Reads by id, which sees a write at once.
  private async Task<bool> IsIndexedAsync(HttpClient client, Identity bundleId, Identity sheetId)
  {
    string url = QueryString.Build(
      Uri.EscapeDataString(_alias) + "/_doc/" + Uri.EscapeDataString(OpenSearchDocumentIds.ForSheet(bundleId, sheetId)),
      new KeyValuePair<string, string>("routing", bundleId.Value.ToString()));
    using (HttpResponseMessage response = await client.GetAsync(url, Ct))
    {
      return response.StatusCode == HttpStatusCode.OK;
    }
  }

  private static OutboxMessage BundleIndexed(Identity bundleId) =>
    new(Identity.FromGuid(Guid.NewGuid()), OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundleId), UploadedAt.UtcDateTime, TestActors.System, UploadedAt);

  private static Bundle AddBundle(ScriniumDbContext context, long number)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, UploadedAt, TestPrincipals.Alice);
    context.Bundles.Add(bundle);
    return bundle;
  }

  private static List<Sheet> AddSheets(ScriniumDbContext context, Identity bundleId, int count)
  {
    SourceFile file = SourceFile.CreateOriginal(
      Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "synthetic.pdf", ContentTypes.Pdf, 100, Guid.NewGuid().ToString("N").PadRight(SourceFile.ContentHashLength, '0'), count);
    context.SourceFiles.Add(file);
    List<Sheet> sheets = [.. Enumerable.Range(0, count).Select(i => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundleId, SheetPositions.First + (i * SheetPositions.Step), file.Id, i, UploadedAt, TestPrincipals.Alice))];
    context.Sheets.AddRange(sheets);
    return sheets;
  }

  private async Task<bool> DispatchAsync(HttpClient client)
  {
    await using (ScriniumDbContext context = Database.CreateContext())
    {
      OutboxDispatcher dispatcher = new(
        new OutboxRepository(context, new UuidV7IdGenerator(TimeProvider.System), TimeProvider.System),
        [CreateConsumer(context, client)],
        [],
        Options.Create(new OutboxOptions()),
        new OutboxWorkerId("worker-a"),
        NullLogger<OutboxDispatcher>.Instance);
      return await dispatcher.DispatchBatchAsync(Ct);
    }
  }

  private SearchIndexConsumer CreateConsumer(ScriniumDbContext context, HttpClient client)
  {
    SheetRepository sheets = new(context);
    return new SearchIndexConsumer(
      sheets,
      new BundleRepository(context),
      new SheetIndexEntryBuilder(new SourceFileRepository(context), sheets),
      TestSearchService.Create(client, _alias),
      new PostgresIndexWriteLock(context),
      new SearchIndexRebuildRepository(context, new UuidV7IdGenerator(TimeProvider.System), TestActors.PersonOrigin, TimeProvider.System),
      new SearchMappingState(),
      new SearchOutagePause(TimeProvider.System),
      NullLogger<SearchIndexConsumer>.Instance);
  }

  private async Task<(long? Sheets, long? Bundles)> CountIndexedAsync(HttpClient client)
  {
    using (HttpResponseMessage refresh = await client.PostAsync(Uri.EscapeDataString(_alias) + "/_refresh", null, Ct))
    {
      refresh.EnsureSuccessStatusCode();
    }

    SearchIndexStats? stats = await new OpenSearchClusterReader(client, _alias).GetIndexStatsAsync(_alias, Ct);
    return (stats?.Sheets, stats?.Bundles);
  }

  private async Task<HttpClient> StartAsync()
  {
    _database = await _postgres.CreateEmptyDatabaseAsync(GetType(), Ct);
    await using (ScriniumDbContext context = _database.CreateContext())
    {
      await context.Database.MigrateAsync(Ct);
    }

    OpenSearchTestIndex node = await _openSearch.IndexForAsync(GetType(), Ct);
    _alias = TestNames.For(GetType());
    HttpClient client = node.CreateClient();
    try
    {
      await new OpenSearchIndexInitializer(client, _alias, TimeProvider.System).EnsureSchemaAsync(Ct);
      return client;
    }
    catch
    {
      client.Dispose();
      throw;
    }
  }
}