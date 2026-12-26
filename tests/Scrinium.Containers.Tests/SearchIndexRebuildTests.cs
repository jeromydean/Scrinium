using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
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

namespace Scrinium.Containers.Tests;

// ADMIN-1: a rebuild on real PostgreSQL and OpenSearch. Each test has its own database (rebuilds are one at a time)
// and its own alias.
public sealed class SearchIndexRebuildTests
{
  private const string Worker = "worker-a";
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
  private static readonly TimeSpan CommitWait = TimeSpan.FromSeconds(10);

  private readonly PostgresFixture _postgres;
  private readonly OpenSearchFixture _openSearch;
  private readonly string _token = "user_test-" + Guid.NewGuid().ToString("N")[..12];
  private readonly string _word = "synthword" + Guid.NewGuid().ToString("N")[..12];
  private readonly string _changedWord = "changedword" + Guid.NewGuid().ToString("N")[..12];

  public SearchIndexRebuildTests(PostgresFixture postgres, OpenSearchFixture openSearch)
  {
    _postgres = postgres;
    _openSearch = openSearch;
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [ContainerFact]
  public async Task RunAsync_SheetChangesAfterTheBackfillCopiedIt_AliasMovesToANewIndexWithEveryCurrentSheet()
  {
    await using (Harness harness = await Harness.StartAsync(_postgres, _openSearch, GetType(), Ct))
    {
      List<Seeded> bundles = [await SeedAsync(harness, 2), await SeedAsync(harness, 2), await SeedAsync(harness, 2)];
      string? oldIndex = await harness.Admin.GetLiveIndexAsync(Ct);
      await SearchUntilAsync(harness.Search, _word, 3);
      Seeded changed = bundles[1];
      bool changedDuringRebuild = false;
      long foundDuringRebuild = -1;
      harness.Source.OnNextBundleIds = async (after, result) =>
      {
        if (after is null || result.Count > 0 || changedDuringRebuild)
        {
          return;
        }

        // The backfill has copied every bundle; the alias still answers from the old index.
        foundDuringRebuild = (await harness.Search.SearchSheetsAsync(Request(_word), [_token], Ct)).Total;
        await ChangeFirstPageAsIndexerAsync(harness, changed);
        changedDuringRebuild = true;
      };
      SearchIndexRebuild claimed = await RequestAndClaimAsync(harness);

      SearchIndexRebuildState outcome = await harness.Runner.RunAsync(claimed, Worker, Ct);

      Assert.Equal(SearchIndexRebuildState.Done, outcome);
      Assert.True(changedDuringRebuild);
      Assert.Equal(3, foundDuringRebuild);
      string? live = await harness.Admin.GetLiveIndexAsync(Ct);
      Assert.NotNull(live);
      Assert.NotEqual(oldIndex, live);
      Assert.True(SearchIndexNames.IsConcreteOf(harness.Alias, live));
      Assert.False(await harness.Admin.IndexExistsAsync(oldIndex!, Ct)); // The initializer created it, so it is not null.
      SheetSearchResult found = await SearchUntilAsync(harness.Search, _changedWord, 1);
      Assert.Equal(changed.Sheets[0].Id, Assert.Single(found.Hits).SheetId);
      // The changed word is on the first page, the other on the second: the new index has the bundle's whole entry.
      Assert.Equal(changed.Bundle.Id, Assert.Single((await SearchUntilAsync(harness.Search, _changedWord + " " + _word, 1)).Hits).BundleId);
      SearchIndexStats? stats = await harness.Cluster.GetIndexStatsAsync(harness.Alias, Ct);
      Assert.Equal((6L, 3L), (stats?.Sheets, stats?.Bundles));
      SearchIndexSettings? settings = await harness.Admin.GetSettingsAsync(live, Ct);
      Assert.Equal((0, "1s"), (settings?.Replicas, settings?.RefreshInterval));
      SearchIndexRebuild? row = await harness.Rebuilds.GetAsync(claimed.Id, Ct);
      Assert.Equal((SearchIndexRebuildState.Done, 6L, 6L, live), (row?.State, row?.Done, row?.Total, row?.TargetIndex));
    }
  }

  [ContainerFact]
  public async Task RunAsync_CancelledDuringTheBackfill_DeletesTheNewIndexAndLeavesTheAlias()
  {
    await using (Harness harness = await Harness.StartAsync(_postgres, _openSearch, GetType(), Ct))
    {
      await SeedAsync(harness, 2);
      string? oldIndex = await harness.Admin.GetLiveIndexAsync(Ct);
      SearchIndexRebuild claimed = await RequestAndClaimAsync(harness);
      harness.Source.OnNextBundleIds = async (after, _) =>
      {
        if (after is null)
        {
          await using (ScriniumDbContext context = harness.Database.CreateContext())
          {
            Assert.Equal(SearchIndexCancelResult.CancelRequested, await Harness.CreateRebuilds(context).RequestCancelAsync(claimed.Id, Ct));
          }
        }
      };

      SearchIndexRebuildState outcome = await harness.Runner.RunAsync(claimed, Worker, Ct);

      Assert.Equal(SearchIndexRebuildState.Cancelled, outcome);
      SearchIndexRebuild? row = await harness.Rebuilds.GetAsync(claimed.Id, Ct);
      Assert.Equal(SearchIndexRebuildState.Cancelled, row?.State);
      Assert.False(await harness.Admin.IndexExistsAsync(row!.TargetIndex!, Ct)); // The row exists and was named before the backfill.
      Assert.Equal(oldIndex, await harness.Admin.GetLiveIndexAsync(Ct));
    }
  }

  [ContainerFact]
  public async Task UpdateSettingsAsync_OneReplicaOnASingleNode_ShowsInSettingsAndTheClusterExplainsTheUnassignedReplica()
  {
    await using (Harness harness = await Harness.StartAsync(_postgres, _openSearch, GetType(), Ct))
    {
      string live = await harness.Admin.GetLiveIndexAsync(Ct) ?? throw new InvalidOperationException("The initializer made no index.");

      await harness.Admin.UpdateSettingsAsync(live, 1, "30s", Ct);

      SearchIndexSettings? settings = await harness.Admin.GetSettingsAsync(live, Ct);
      Assert.Equal((1, 1, "30s"), (settings?.Shards, settings?.Replicas, settings?.RefreshInterval));
      Assert.Equal(IndexHealth.Yellow, await harness.Admin.GetHealthAsync(live, Ct));
      SearchClusterView cluster = await harness.Cluster.GetClusterAsync(Ct);
      Assert.Equal(1, cluster.DataNodes);
      SearchShard replica = Assert.Single(cluster.Shards, s => s.Index == live && !s.Primary);
      Assert.Equal(("UNASSIGNED", AllocationExplanations.SameNode), (replica.State, replica.UnassignedReason));
      Assert.Single(cluster.Shards, s => s.Index == live && s.Primary && s.State == "STARTED");
    }
  }

  [ContainerFact]
  public async Task SearchIndexRebuilds_SecondActiveRowInserted_TheUniqueIndexRefusesIt()
  {
    await using (Harness harness = await Harness.StartAsync(_postgres, _openSearch, GetType(), Ct))
    {
      Assert.NotNull(await harness.Rebuilds.RequestAsync(1, 0, "1s", Ct));
      await using (ScriniumDbContext context = harness.Database.CreateContext())
      {
        context.SearchIndexRebuilds.Add(SearchIndexRebuild.Request(Identity.FromGuid(Guid.NewGuid()), 1, 0, "1s", TestPrincipals.Alice, UploadedAt.UtcDateTime));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(Ct));
      }

      Assert.Null(await harness.Rebuilds.RequestAsync(1, 0, "1s", Ct));
    }
  }

  [ContainerFact]
  public async Task ClaimAsync_OnPostgres_TakesTheLeaseOnceUntilItRunsOut()
  {
    await using (Harness harness = await Harness.StartAsync(_postgres, _openSearch, GetType(), Ct))
    {
      SearchIndexRebuild? requested = await harness.Rebuilds.RequestAsync(1, 0, "1s", Ct);

      SearchIndexRebuild? first = await harness.Rebuilds.ClaimAsync(Worker, Lease, Ct);
      SearchIndexRebuild? second = await harness.Rebuilds.ClaimAsync("worker-b", Lease, Ct);

      Assert.Equal((requested?.Id, Worker), (first?.Id, first?.LockedBy));
      Assert.Null(second);
    }
  }

  [ContainerFact]
  public async Task NextBundleIdsAsync_OnPostgres_WalksTheBundlesInUuidOrder()
  {
    await using (Harness harness = await Harness.StartAsync(_postgres, _openSearch, GetType(), Ct))
    {
      List<Identity> seeded = [(await SeedAsync(harness, 1, index: false)).Bundle.Id, (await SeedAsync(harness, 1, index: false)).Bundle.Id, (await SeedAsync(harness, 1, index: false)).Bundle.Id];
      List<string> expected = [.. seeded.Select(id => id.Value.ToString("D")).Order(StringComparer.Ordinal)];

      IReadOnlyList<Identity> first = await harness.Source.NextBundleIdsAsync(null, 2, Ct);
      IReadOnlyList<Identity> rest = await harness.Source.NextBundleIdsAsync(first[^1], 2, Ct);

      Assert.Equal(expected, first.Concat(rest).Select(id => id.Value.ToString("D")));
      Assert.Equal((3L, 3L), (await harness.Source.CountSheetsAsync(Ct), await harness.Source.CountBundlesAsync(Ct)));
    }
  }

  private static SheetSearchRequest Request(string query) => new(query, 0, 20, SheetSearchFilters.None);

  private async Task<SheetSearchResult> SearchUntilAsync(OpenSearchSearchService search, string query, int total)
  {
    SheetSearchResult result = SheetSearchResult.Empty;
    bool reached = await Poll.UntilAsync(
      async () =>
      {
        result = await search.SearchSheetsAsync(Request(query), [_token], Ct);
        return result.Total == total;
      },
      CommitWait,
      Ct);
    Assert.True(reached, "Search for '" + query + "' still returns " + result.Total + " after " + CommitWait.TotalSeconds + " s.");
    return result;
  }

  private static async Task<SearchIndexRebuild> RequestAndClaimAsync(Harness harness)
  {
    Assert.NotNull(await harness.Rebuilds.RequestAsync(1, 0, "1s", Ct));
    SearchIndexRebuild? claimed = await harness.Rebuilds.ClaimAsync(Worker, Lease, Ct);
    Assert.NotNull(claimed);
    return claimed;
  }

  // A bundle whose pages carry the test's word, its ACL giving the test's token, and (by default) its sheets in the live index.
  private async Task<Seeded> SeedAsync(Harness harness, int pages, bool index = true)
  {
    Seeded seeded;
    await using (ScriniumDbContext context = harness.Database.CreateContext())
    {
      long number = await new PostgresDocumentNumberAllocator(context).NextAsync(Ct);
      string contentHash = Guid.NewGuid().ToString("N").PadRight(SourceFile.ContentHashLength, '0');
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, contentHash, pages);
      context.SourceFiles.Add(file);
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, UploadedAt, TestPrincipals.Alice);
      context.Bundles.Add(bundle);
      List<Sheet> sheets = Enumerable.Range(0, pages)
        .Select(i => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First + (i * SheetPositions.Step), file.Id, i, UploadedAt, TestPrincipals.Alice))
        .ToList();
      context.Sheets.AddRange(sheets);
      context.PageTexts.AddRange(Enumerable.Range(0, pages).Select(i => PageText.Create(file.Id, i, "Synthetic page " + i + " mentions " + _word, PageTextSource.TextLayer)));
      await context.SaveChangesAsync(Ct);
      await new AclRepository(context, new UuidV7IdGenerator(TimeProvider.System)).AddAsync(bundle.Id, AccessEntry.ForTokens([_token], AccessLevel.Manage, AclSource.Person), UploadedAt, null, Ct);
      seeded = new Seeded(bundle, file, sheets);
    }

    if (index)
    {
      await WriteAsync(harness, seeded, IndexTargets.LiveOnly);
    }

    return seeded;
  }

  // What the indexer does for a page text change: commit it, then write the sheet to the targets the active rebuild needs.
  private async Task ChangeFirstPageAsIndexerAsync(Harness harness, Seeded bundle)
  {
    await using (ScriniumDbContext context = harness.Database.CreateContext())
    {
      await context.PageTexts
        .Where(p => p.SourceFileId == bundle.File.Id && p.SourceIndex == 0)
        .ExecuteUpdateAsync(u => u.SetProperty(p => p.Text, "Synthetic page 0 now reads " + _changedWord), Ct);
      IndexTargets targets = IndexTargets.For(false, await Harness.CreateRebuilds(context).GetActiveAsync(Ct));
      Assert.NotNull(targets.RebuildIndex);
      await WriteAsync(harness, bundle, targets);
    }
  }

  private static async Task WriteAsync(Harness harness, Seeded bundle, IndexTargets targets)
  {
    await using (ScriniumDbContext context = harness.Database.CreateContext())
    {
      IReadOnlyList<Sheet> sheets = await new SheetRepository(context).GetByIdsAsync([.. bundle.Sheets.Select(s => s.Id)], Ct);
      Dictionary<Identity, Bundle> bundles = (await new BundleRepository(context).GetByIdsAsync([bundle.Bundle.Id], Ct)).ToDictionary(b => b.Id);
      SheetIndexEntries built = await new SheetIndexEntryBuilder(new SourceFileRepository(context), new SheetRepository(context)).BuildAsync([.. sheets], bundles, Ct);
      Assert.Empty(built.Problems);
      await harness.Search.UpdateAsync(TestBatches.Of(built.Entries.Values), targets, Ct);
    }
  }

  private sealed record Seeded(Bundle Bundle, SourceFile File, IReadOnlyList<Sheet> Sheets);

  // A rebuild source that lets a test act between the backfill's reads, as a concurrent change or cancel would.
  private sealed class HookedSource : ISearchRebuildSource
  {
    private readonly ISearchRebuildSource _inner;

    public HookedSource(ISearchRebuildSource inner)
    {
      _inner = inner;
    }

    public Func<Identity?, IReadOnlyList<Identity>, Task>? OnNextBundleIds { get; set; }

    public Task<long> CountSheetsAsync(CancellationToken ct = default) => _inner.CountSheetsAsync(ct);

    public Task<long> CountBundlesAsync(CancellationToken ct = default) => _inner.CountBundlesAsync(ct);

    public async Task<IReadOnlyList<Identity>> NextBundleIdsAsync(Identity? after, int count, CancellationToken ct = default)
    {
      IReadOnlyList<Identity> result = await _inner.NextBundleIdsAsync(after, count, ct);
      if (OnNextBundleIds is { } hook)
      {
        await hook(after, result);
      }

      return result;
    }
  }

  // The Worker's rebuild parts on one scope's context, as in production, against the test's database and alias.
  private sealed class Harness : IAsyncDisposable
  {
    private readonly ScriniumDbContext _context;
    private readonly HttpClient _client;

    private Harness(PostgresTestDatabase database, string alias, HttpClient client)
    {
      Database = database;
      Alias = alias;
      _client = client;
      _context = database.CreateContext();
      Rebuilds = CreateRebuilds(_context);
      Source = new HookedSource(new SearchRebuildSource(_context));
      Search = TestSearchService.Create(client, alias);
      Admin = new OpenSearchIndexAdmin(client, alias);
      Cluster = new OpenSearchClusterReader(client, alias);
      Runner = new SearchIndexRebuildRunner(
        Rebuilds,
        Source,
        new SheetRepository(_context),
        new BundleRepository(_context),
        new SheetIndexEntryBuilder(new SourceFileRepository(_context), new SheetRepository(_context)),
        Search,
        Admin,
        new PostgresIndexWriteLock(_context),
        new CurrentWork(),
        TimeProvider.System,
        NullLogger<SearchIndexRebuildRunner>.Instance);
    }

    public PostgresTestDatabase Database { get; }

    public string Alias { get; }

    public SearchIndexRebuildRepository Rebuilds { get; }

    public HookedSource Source { get; }

    public OpenSearchSearchService Search { get; }

    public OpenSearchIndexAdmin Admin { get; }

    public OpenSearchClusterReader Cluster { get; }

    public SearchIndexRebuildRunner Runner { get; }

    public static async Task<Harness> StartAsync(PostgresFixture postgres, OpenSearchFixture openSearch, Type testClass, CancellationToken ct)
    {
      PostgresTestDatabase database = await postgres.CreateEmptyDatabaseAsync(testClass, ct);
      await using (ScriniumDbContext context = database.CreateContext())
      {
        await context.Database.MigrateAsync(ct);
      }

      OpenSearchTestIndex node = await openSearch.IndexForAsync(testClass, ct);
      string alias = TestNames.For(testClass);
      HttpClient client = node.CreateClient();
      await new OpenSearchIndexInitializer(client, alias, TimeProvider.System).EnsureSchemaAsync(ct);
      return new Harness(database, alias, client);
    }

    public static SearchIndexRebuildRepository CreateRebuilds(ScriniumDbContext context) =>
      new(context, new UuidV7IdGenerator(TimeProvider.System), TestActors.PersonOrigin, TimeProvider.System);

    public async ValueTask DisposeAsync()
    {
      string? live = await Admin.GetLiveIndexAsync(CancellationToken.None);
      if (live is not null)
      {
        await Admin.DeleteIndexAsync(live, CancellationToken.None);
      }

      _client.Dispose();
      await _context.DisposeAsync();
    }
  }
}