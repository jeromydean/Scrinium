using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Worker.Handlers;

namespace Scrinium.Containers.Tests;

// SEARCH-24: a bundle's entry follows its sheets and properties. The real SearchIndexConsumer handles the messages each
// change writes, on real PostgreSQL and OpenSearch; a rebuild then writes the same entries. Each test has its own database
// (a rebuild takes every bundle in it) and its own alias.
public sealed class BundleEntryTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly string[] Token = ["user_entry"];
  private static readonly string[] OtherToken = ["user_entry-other"];

  private readonly PostgresFixture _postgres;
  private readonly OpenSearchFixture _openSearch;
  private PostgresTestDatabase? _database;
  private string _alias = string.Empty;

  public BundleEntryTests(PostgresFixture postgres, OpenSearchFixture openSearch)
  {
    _postgres = postgres;
    _openSearch = openSearch;
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private PostgresTestDatabase Database => _database ?? throw new InvalidOperationException("StartAsync wasn't called.");

  [ContainerFact]
  public async Task HandleBatchAsync_UploadIntoAnExistingBundle_ItsWordsAndFileJoinTheEntry()
  {
    using (HttpClient client = await StartAsync())
    {
      Identity bundle = await AddBundleAsync();
      List<Sheet> first = await AddFileAsync(bundle, "first.pdf", SheetPositions.First, "acme");
      await HandleAsync(client, [.. first.Select(Indexed)]);
      Assert.Equal(0, await TotalAsync(client, "acme warranty"));

      List<Sheet> second = await AddFileAsync(bundle, "second.pdf", SheetPositions.First * 2, "warranty");
      await HandleAsync(client, [.. second.Select(Indexed)]);

      Assert.Equal(1, await TotalAsync(client, "acme warranty"));
      JsonNode? entry = await EntryAsync(client, bundle);
      Assert.Equal("""["first.pdf","second.pdf"]""", entry?["file_name"]?.ToJsonString());
      Assert.Equal(2, entry?["page_count"]?.GetValue<int>());
      Assert.Equal(first[0].Id.Value.ToString(), entry?["sheet_id"]?.GetValue<string>());
    }
  }

  [ContainerFact]
  public async Task HandleBatchAsync_SheetMovedToAnotherBundle_BothEntriesFollow()
  {
    using (HttpClient client = await StartAsync())
    {
      Identity source = await AddBundleAsync();
      Identity target = await AddBundleAsync();
      List<Sheet> sheets = await AddFileAsync(source, "source.pdf", SheetPositions.First, "acme", "warranty");
      List<Sheet> other = await AddFileAsync(target, "target.pdf", SheetPositions.First, "beta");
      await HandleAsync(client, [.. sheets.Concat(other).Select(Indexed)]);
      Assert.Equal((1L, 0L), (await TotalAsync(client, "acme warranty"), await TotalAsync(client, "beta warranty")));

      await using (ScriniumDbContext context = Database.CreateContext())
      {
        Sheet moved = await context.Sheets.SingleAsync(s => s.Id == sheets[1].Id, Ct);
        moved.MoveTo(target, SheetPositions.First * 2);
        await context.SaveChangesAsync(Ct);
      }

      await HandleAsync(client, Message(OutboxMessageTypes.SheetRemoved, OutboxPayload.ForSheet(sheets[1].Id, source)), Message(OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sheets[1].Id, target)));

      Assert.Equal((0L, 1L), (await TotalAsync(client, "acme warranty"), await TotalAsync(client, "beta warranty")));
    }
  }

  [ContainerFact]
  public async Task HandleBatchAsync_PropertyTagAndAccessChange_TheEntryFollowsEach()
  {
    using (HttpClient client = await StartAsync())
    {
      Identity bundleId = await AddBundleAsync();
      await HandleAsync(client, [.. (await AddFileAsync(bundleId, "lease.pdf", SheetPositions.First, "acme", "warranty")).Select(Indexed)]);
      Identity tag = Identity.FromGuid(Guid.NewGuid());
      await using (ScriniumDbContext context = Database.CreateContext())
      {
        context.Tags.Add(Tag.Create(tag, "Synthetic tag", TagColor.Teal, null, UploadedAt, TestPrincipals.Alice));
        context.BundleTags.Add(BundleTag.Create(bundleId, tag, UploadedAt, TestPrincipals.Alice));
        Bundle bundle = await context.Bundles.SingleAsync(b => b.Id == bundleId, Ct);
        bundle.ChangeProperties(new BundlePropertiesChange(true, "Signed covenant", false, null), UploadedAt, TestPrincipals.Alice);
        await context.SaveChangesAsync(Ct);
      }

      await HandleAsync(client, Message(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundleId)));

      Assert.Equal(1, await TotalAsync(client, "covenant acme warranty"));
      Assert.Equal(1, await TotalAsync(client, "warranty", filters: new SheetSearchFilters { TagIds = [tag.Value] }));

      await using (ScriniumDbContext context = Database.CreateContext())
      {
        await new AclRepository(context, new UuidV7IdGenerator(TimeProvider.System)).ReplaceAsync(bundleId, [.. AccessEntry.ForTokens(OtherToken, AccessLevel.Manage, AclSource.Person)], UploadedAt, null, Ct);
        await context.SaveChangesAsync(Ct);
      }

      await HandleAsync(client, Message(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundleId)));

      Assert.Equal((0L, 1L), (await TotalAsync(client, "acme warranty"), await TotalAsync(client, "acme warranty", OtherToken)));
    }
  }

  [ContainerFact]
  public async Task HandleBatchAsync_SheetsRemovedOneByOne_TheEntryLosesTheirWordsThenGoes()
  {
    using (HttpClient client = await StartAsync())
    {
      Identity bundle = await AddBundleAsync();
      List<Sheet> sheets = await AddFileAsync(bundle, "lease.pdf", SheetPositions.First, "acme", "warranty");
      await HandleAsync(client, [.. sheets.Select(Indexed)]);

      await RemoveAsync(client, sheets[1]);
      Assert.Equal((0L, 1L), (await TotalAsync(client, "warranty"), await TotalAsync(client, "acme")));

      await RemoveAsync(client, sheets[0]);
      Assert.Equal(0, await TotalAsync(client, string.Empty));
      Assert.Null(await EntryAsync(client, bundle));
    }
  }

  [ContainerFact]
  public async Task RunAsync_Rebuild_WritesTheSameEntriesTheIndexerDid()
  {
    using (HttpClient client = await StartAsync())
    {
      Identity first = await AddBundleAsync();
      Identity second = await AddBundleAsync();
      List<Sheet> sheets =
      [
        .. await AddFileAsync(first, "first.pdf", SheetPositions.First, "acme", "filler"),
        .. await AddFileAsync(first, "scan.pdf", SheetPositions.First * 3, "warranty"),
        .. await AddFileAsync(second, "second.pdf", SheetPositions.First, "acme warranty"),
      ];
      await HandleAsync(client, [.. sheets.Select(Indexed)]);
      List<string?> before = [(await EntryAsync(client, first))?.ToJsonString(), (await EntryAsync(client, second))?.ToJsonString()];
      OpenSearchIndexAdmin admin = new(client, _alias);
      string? oldIndex = await admin.GetLiveIndexAsync(Ct);

      await RebuildAsync(client);

      Assert.NotEqual(oldIndex, await admin.GetLiveIndexAsync(Ct));
      Assert.All(before, Assert.NotNull);
      Assert.Equal(before, [(await EntryAsync(client, first))?.ToJsonString(), (await EntryAsync(client, second))?.ToJsonString()]);
      // The page texts aren't in _source, so search for them.
      Assert.Equal((2L, 1L), (await TotalAsync(client, "acme warranty"), await TotalAsync(client, "\"acme warranty\"")));
    }
  }

  [ContainerFact]
  public async Task RunAsync_IndexerWritesTheSameBundlesMeanwhile_TheNewIndexHasTheirCurrentEntries()
  {
    using (HttpClient client = await StartAsync())
    {
      List<Identity> bundles = [];
      for (int i = 0; i < 5; i++)
      {
        Identity bundle = await AddBundleAsync();
        bundles.Add(bundle);
        await HandleAsync(client, [.. (await AddFileAsync(bundle, "synthetic.pdf", SheetPositions.First, "acme", "warranty")).Select(Indexed)]);
      }

      Task rebuild = RebuildAsync(client);
      int round = 0;
      do
      {
        round++;
        await using (ScriniumDbContext context = Database.CreateContext())
        {
          foreach (Bundle bundle in await context.Bundles.ToListAsync(Ct))
          {
            bundle.ChangeProperties(new BundlePropertiesChange(true, "Round " + round, false, null), UploadedAt, TestPrincipals.Alice);
          }

          await context.SaveChangesAsync(Ct);
        }

        await HandleAsync(client, [.. bundles.Select(b => Message(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(b)))]);
      }
      while (!rebuild.IsCompleted);

      await rebuild;
      List<string?> rebuilt = await EntriesAsync();
      await HandleAsync(client, [.. bundles.Select(b => Message(OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(b)))]);

      Assert.All(rebuilt, entry => Assert.Contains("Round " + round, entry, StringComparison.Ordinal));
      Assert.Equal(await EntriesAsync(), rebuilt);

      async Task<List<string?>> EntriesAsync()
      {
        List<string?> entries = [];
        foreach (Identity bundle in bundles)
        {
          entries.Add((await EntryAsync(client, bundle))?.ToJsonString());
        }

        return entries;
      }
    }
  }

  private static OutboxMessage Indexed(Sheet sheet) => Message(OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sheet.Id, sheet.BundleId));

  private static OutboxMessage Message(string type, string payload) =>
    new(Identity.FromGuid(Guid.NewGuid()), type, payload, UploadedAt.UtcDateTime, TestActors.System, UploadedAt);

  private async Task RemoveAsync(HttpClient client, Sheet sheet)
  {
    await using (ScriniumDbContext context = Database.CreateContext())
    {
      await context.Sheets.Where(s => s.Id == sheet.Id).ExecuteDeleteAsync(Ct);
    }

    await HandleAsync(client, Message(OutboxMessageTypes.SheetRemoved, OutboxPayload.ForSheet(sheet.Id, sheet.BundleId)));
  }

  private async Task RebuildAsync(HttpClient client)
  {
    OpenSearchIndexAdmin admin = new(client, _alias);
    await using (ScriniumDbContext context = Database.CreateContext())
    {
      SearchIndexRebuildRepository rebuilds = new(context, new UuidV7IdGenerator(TimeProvider.System), TestActors.PersonOrigin, TimeProvider.System);
      Assert.NotNull(await rebuilds.RequestAsync(1, 0, "1s", Ct));
      SearchIndexRebuild? claimed = await rebuilds.ClaimAsync("worker-a", TimeSpan.FromMinutes(2), Ct);
      Assert.NotNull(claimed);
      SheetRepository sheetRepository = new(context);
      SearchIndexRebuildRunner runner = new(
        rebuilds,
        new SearchRebuildSource(context),
        sheetRepository,
        new BundleRepository(context),
        new SheetIndexEntryBuilder(new SourceFileRepository(context), sheetRepository),
        TestSearchService.Create(client, _alias),
        admin,
        new PostgresIndexWriteLock(context),
        new CurrentWork(),
        TimeProvider.System,
        NullLogger<SearchIndexRebuildRunner>.Instance);
      Assert.Equal(SearchIndexRebuildState.Done, await runner.RunAsync(claimed, "worker-a", Ct));
    }
  }

  // Runs the consumer as the Worker does, then makes its writes searchable.
  private async Task HandleAsync(HttpClient client, params OutboxMessage[] messages)
  {
    await using (ScriniumDbContext context = Database.CreateContext())
    {
      SheetRepository sheets = new(context);
      SearchIndexConsumer consumer = new(
        sheets,
        new BundleRepository(context),
        new SheetIndexEntryBuilder(new SourceFileRepository(context), sheets),
        TestSearchService.Create(client, _alias),
        new PostgresIndexWriteLock(context),
        new SearchIndexRebuildRepository(context, new UuidV7IdGenerator(TimeProvider.System), TestActors.PersonOrigin, TimeProvider.System),
        new SearchMappingState(),
        new SearchOutagePause(TimeProvider.System),
        NullLogger<SearchIndexConsumer>.Instance);
      IReadOnlyList<DeliveryOutcome> outcomes = await consumer.HandleBatchAsync(messages, Ct);
      Assert.All(outcomes, o => Assert.Null(o.Error));
    }

    using (HttpResponseMessage refresh = await client.PostAsync(Uri.EscapeDataString(_alias) + "/_refresh", null, Ct))
    {
      refresh.EnsureSuccessStatusCode();
    }
  }

  private async Task<long> TotalAsync(HttpClient client, string query, string[]? tokens = null, SheetSearchFilters? filters = null) =>
    (await TestSearchService.Create(client, _alias).SearchSheetsAsync(new SheetSearchRequest(query, 0, 20, filters ?? SheetSearchFilters.None), tokens ?? Token, Ct)).Total;

  // The entry's _source, or null when the bundle has none.
  private async Task<JsonNode?> EntryAsync(HttpClient client, Identity bundle)
  {
    string url = QueryString.Build(
      Uri.EscapeDataString(_alias) + "/_doc/" + Uri.EscapeDataString(OpenSearchDocumentIds.ForBundle(bundle)),
      new KeyValuePair<string, string>("routing", bundle.Value.ToString()));
    using (HttpResponseMessage response = await client.GetAsync(url, Ct))
    {
      return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))?["_source"];
    }
  }

  private async Task<Identity> AddBundleAsync()
  {
    await using (ScriniumDbContext context = Database.CreateContext())
    {
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), await new PostgresDocumentNumberAllocator(context).NextAsync(Ct), UploadedAt, TestPrincipals.Alice);
      context.Bundles.Add(bundle);
      await context.SaveChangesAsync(Ct);
      await new AclRepository(context, new UuidV7IdGenerator(TimeProvider.System)).AddAsync(bundle.Id, AccessEntry.ForTokens(Token, AccessLevel.Manage, AclSource.Person), UploadedAt, null, Ct);
      return bundle.Id;
    }
  }

  // A file whose pages have these texts, attached to the bundle from a position on.
  private async Task<List<Sheet>> AddFileAsync(Identity bundle, string fileName, long position, params string[] pageTexts)
  {
    await using (ScriniumDbContext context = Database.CreateContext())
    {
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), fileName, ContentTypes.Pdf, 100, Guid.NewGuid().ToString("N").PadRight(SourceFile.ContentHashLength, '0'), pageTexts.Length);
      context.SourceFiles.Add(file);
      List<Sheet> sheets = [.. pageTexts.Select((_, i) => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle, position + (i * SheetPositions.Step), file.Id, i, UploadedAt, TestPrincipals.Alice))];
      context.Sheets.AddRange(sheets);
      context.PageTexts.AddRange(pageTexts.Select((text, i) => PageText.Create(file.Id, i, text, PageTextSource.TextLayer)));
      await context.SaveChangesAsync(Ct);
      return sheets;
    }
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