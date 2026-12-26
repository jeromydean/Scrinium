using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Access;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Search;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.Infrastructure.Services;

namespace Scrinium.Containers.Tests;

// POC-5b slices 3 and 4 on real PostgreSQL and OpenSearch: an Access tag's grant rows reach the index as the indexer
// writes a BundleIndexed bundle, "Routed to me" filters on the tags field, the pending count's SQL, and a rule change
// re-applied and re-indexed. Each test makes its own groups, tag and bundles in the class's shared database and index.
public sealed class AccessTagRoutingTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly TimeSpan CommitWait = TimeSpan.FromSeconds(10);
  private static readonly Identity RuleChangeId = Identity.FromGuid(new Guid("0e000000-0000-4000-8000-000000000002"));

  private readonly PostgresFixture _postgres;
  private readonly OpenSearchFixture _openSearch;
  private readonly string _word = "synthword" + Guid.NewGuid().ToString("N")[..12];
  private readonly string _coding = PrincipalTokens.ForGroup(Identity.FromGuid(Guid.NewGuid()));
  private readonly string _audit = PrincipalTokens.ForGroup(Identity.FromGuid(Guid.NewGuid()));
  private string _index = string.Empty;

  public AccessTagRoutingTests(PostgresFixture postgres, OpenSearchFixture openSearch)
  {
    _postgres = postgres;
    _openSearch = openSearch;
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  private static AccessCaller Alice => new(TestPrincipals.Alice, [TestPrincipals.AliceToken], ManageAny: false);

  [ContainerFact]
  public async Task RemoveTagAsync_IndexedBundle_GrantGroupLosesItUnlessItsHandOffRowGivesRead()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    using (HttpClient client = await ClientAsync())
    {
      OpenSearchSearchService search = TestSearchService.Create(client, _index);
      Identity tag = await AddAccessTagAsync(database, [new AccessTagGrantSpec(_coding, AccessLevel.Write, false), new AccessTagGrantSpec(_audit, AccessLevel.Write, true)]);
      Seeded bundle = await SeedAsync(database);

      await EditAsync(database, s => s.AddTagAsync(bundle.Bundle.Id, Alice, tag, Ct));
      await IndexAsync(database, search, bundle);
      await SearchUntilAsync(search, [_coding], 1);
      await SearchUntilAsync(search, [_audit], 1);

      await EditAsync(database, s => s.RemoveTagAsync(bundle.Bundle.Id, Alice, tag, Ct));
      await IndexAsync(database, search, bundle);

      // Coding's grant had no keep Read: it loses the document. Audit's hand-off row keeps Read.
      await SearchUntilAsync(search, [_coding], 0);
      await SearchUntilAsync(search, [_audit], 1);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_RoutedTagIds_FindsOnlyBundlesCarryingOneAndAndsWithTheTagFilter()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    using (HttpClient client = await ClientAsync())
    {
      OpenSearchSearchService search = TestSearchService.Create(client, _index);
      Identity routed = await AddAccessTagAsync(database, [new AccessTagGrantSpec(_coding, AccessLevel.Read, false)]);
      Identity plain = await AddPlainTagAsync(database);
      Seeded routedAndPlain = await SeedAsync(database);
      Seeded routedOnly = await SeedAsync(database);
      Seeded plainOnly = await SeedAsync(database);
      await EditAsync(database, s => s.AddTagAsync(routedAndPlain.Bundle.Id, Alice, routed, Ct));
      await EditAsync(database, s => s.AddTagAsync(routedAndPlain.Bundle.Id, Alice, plain, Ct));
      await EditAsync(database, s => s.AddTagAsync(routedOnly.Bundle.Id, Alice, routed, Ct));
      await EditAsync(database, s => s.AddTagAsync(plainOnly.Bundle.Id, Alice, plain, Ct));
      await IndexAsync(database, search, routedAndPlain, routedOnly, plainOnly);
      await SearchUntilAsync(search, [TestPrincipals.AliceToken], 3);

      SheetSearchResult routedToMe = await search.SearchSheetsAsync(Filtered(new() { RoutedToMe = true, RoutedTagIds = [routed.Value] }), [TestPrincipals.AliceToken], Ct);
      SheetSearchResult routedAndTagged = await search.SearchSheetsAsync(Filtered(new() { RoutedToMe = true, RoutedTagIds = [routed.Value], TagIds = [plain.Value] }), [TestPrincipals.AliceToken], Ct);

      Assert.Equal(Ids(routedAndPlain, routedOnly), Sorted(routedToMe));
      Assert.Equal(Ids(routedAndPlain), Sorted(routedAndTagged));
    }
  }

  [ContainerFact]
  public async Task CountPendingAsync_GrantsReplacedThenReapplied_CountsTheBundlesOutOfLineOnPostgreSql()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    Identity tag = await AddAccessTagAsync(database, [new AccessTagGrantSpec(_coding, AccessLevel.Write, false)]);
    Seeded first = await SeedAsync(database);
    Seeded second = await SeedAsync(database);
    await EditAsync(database, s => s.AddTagAsync(first.Bundle.Id, Alice, tag, Ct));
    await EditAsync(database, s => s.AddTagAsync(second.Bundle.Id, Alice, tag, Ct));

    IReadOnlyDictionary<Identity, int> inLine = await CountPendingAsync(database, tag);
    await ReplaceGrantsAsync(database, tag, [new AccessTagGrantSpec(_coding, AccessLevel.Read, false), new AccessTagGrantSpec(_audit, AccessLevel.Read, false)]);
    IReadOnlyDictionary<Identity, int> pending = await CountPendingAsync(database, tag);
    int changed = await ReapplyAsync(database, tag);
    IReadOnlyDictionary<Identity, int> done = await CountPendingAsync(database, tag);

    Assert.Empty(inLine);
    Assert.Equal(2, pending[tag]);
    Assert.Equal(2, changed);
    Assert.Empty(done);
  }

  [ContainerFact]
  public async Task ReapplyAsync_GrantMovedToAnotherGroup_ReindexedBundleFollowsTheNewGroup()
  {
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), Ct);
    using (HttpClient client = await ClientAsync())
    {
      OpenSearchSearchService search = TestSearchService.Create(client, _index);
      Identity tag = await AddAccessTagAsync(database, [new AccessTagGrantSpec(_coding, AccessLevel.Write, false)]);
      Seeded bundle = await SeedAsync(database);
      await EditAsync(database, s => s.AddTagAsync(bundle.Bundle.Id, Alice, tag, Ct));
      await IndexAsync(database, search, bundle);
      await SearchUntilAsync(search, [_coding], 1);
      Assert.Equal(0, (await search.SearchSheetsAsync(Request(), [_audit], Ct)).Total);

      await ReplaceGrantsAsync(database, tag, [new AccessTagGrantSpec(_audit, AccessLevel.Read, false)]);
      Assert.Equal(1, await ReapplyAsync(database, tag));
      // What the indexer does for the BundleIndexed message the re-apply wrote.
      await IndexAsync(database, search, bundle);

      await SearchUntilAsync(search, [_audit], 1);
      await SearchUntilAsync(search, [_coding], 0);
    }
  }

  private SheetSearchRequest Request() => new(_word, 0, 20, SheetSearchFilters.None);

  private SheetSearchRequest Filtered(SheetSearchFilters filters) => new(_word, 0, 20, filters);

  private static List<Identity> Ids(params Seeded[] bundles) => bundles.Select(b => b.Bundle.Id).OrderBy(i => i.Value).ToList();

  private static List<Identity> Sorted(SheetSearchResult result) => result.Hits.Select(h => h.BundleId).OrderBy(i => i.Value).ToList();

  private static BundlePropertiesService Properties(ScriniumDbContext context)
  {
    UuidV7IdGenerator ids = new(TimeProvider.System);
    AccessTagRepository accessTags = new(context, ids, TestActors.PersonOrigin, TimeProvider.System);
    return new BundlePropertiesService(
      context,
      new BundleRepository(context),
      new TagRepository(context, ids, TestActors.PersonOrigin, TimeProvider.System),
      accessTags,
      new AclRepository(context, ids),
      new DocumentTypeRepository(context, ids, TestActors.PersonOrigin, TimeProvider.System),
      new StatusRepository(context, ids, TestActors.PersonOrigin, TimeProvider.System),
      new PrincipalRepository(context, ids, TimeProvider.System),
      new OutboxRepository(context, ids, TimeProvider.System),
      ids,
      TestActors.PersonOrigin,
      TimeProvider.System);
  }

  private static async Task EditAsync(PostgresTestDatabase database, Func<BundlePropertiesService, Task<BundleEditResult>> edit)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      BundleEditResult result = await edit(Properties(context));
      Assert.Equal(BundleEditStatus.Ok, result.Status);
    }
  }

  private static async Task<Identity> AddAccessTagAsync(PostgresTestDatabase database, IReadOnlyList<AccessTagGrantSpec> grants)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      UuidV7IdGenerator ids = new(TimeProvider.System);
      Tag tag = Tag.Create(ids.NewId(), "Routing " + Guid.NewGuid().ToString("N")[..12], TagColor.Teal, null, Now, TestPrincipals.Alice, TagKind.Access);
      Assert.Equal(ListSaveStatus.Saved, await new AccessTagRepository(context, ids, TestActors.PersonOrigin, TimeProvider.System).AddAsync(tag, grants, AccessTagDelegation.None, Ct));
      return tag.Id;
    }
  }

  private static async Task<Identity> AddPlainTagAsync(PostgresTestDatabase database)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      UuidV7IdGenerator ids = new(TimeProvider.System);
      Tag tag = Tag.Create(ids.NewId(), "Plain " + Guid.NewGuid().ToString("N")[..12], TagColor.Teal, null, Now, TestPrincipals.Alice, TagKind.Tag);
      context.Tags.Add(tag);
      await context.SaveChangesAsync(Ct);
      return tag.Id;
    }
  }

  private static async Task ReplaceGrantsAsync(PostgresTestDatabase database, Identity tag, IReadOnlyList<AccessTagGrantSpec> grants)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await new AccessTagRepository(context, new UuidV7IdGenerator(TimeProvider.System), TestActors.PersonOrigin, TimeProvider.System).ReplaceGrantsAsync(tag, grants, TestPrincipals.Alice, Ct);
    }
  }

  private static async Task<IReadOnlyDictionary<Identity, int>> CountPendingAsync(PostgresTestDatabase database, Identity tag)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      return await new AccessTagRepository(context, new UuidV7IdGenerator(TimeProvider.System), TestActors.PersonOrigin, TimeProvider.System).CountPendingAsync([tag], Ct);
    }
  }

  private static async Task<int> ReapplyAsync(PostgresTestDatabase database, Identity tag)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      UuidV7IdGenerator ids = new(TimeProvider.System);
      AccessTagReapplyService service = new(
        context,
        new BundleRepository(context),
        new AccessTagRepository(context, ids, TestActors.PersonOrigin, TimeProvider.System),
        new AclRepository(context, ids),
        new OutboxRepository(context, ids, TimeProvider.System),
        ids,
        TimeProvider.System);
      return await service.ReapplyAsync(tag, RuleChangeId, TestActors.System, Ct);
    }
  }

  // A one-page bundle whose page carries the test's word, Alice holding Manage.
  private async Task<Seeded> SeedAsync(PostgresTestDatabase database)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      long number = await new PostgresDocumentNumberAllocator(context).NextAsync(Ct);
      string contentHash = Guid.NewGuid().ToString("N").PadRight(SourceFile.ContentHashLength, '0');
      SourceFile file = SourceFile.CreateOriginal(
        Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid().ToString("N"), "Synthetic Document " + number + ".pdf", ContentTypes.Pdf, 100, contentHash, 1);
      context.SourceFiles.Add(file);
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), number, Now, TestPrincipals.Alice);
      context.Bundles.Add(bundle);
      Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First, file.Id, 0, Now, TestPrincipals.Alice);
      context.Sheets.Add(sheet);
      context.PageTexts.Add(PageText.Create(file.Id, 0, "Synthetic page mentions " + _word, PageTextSource.TextLayer));
      await context.SaveChangesAsync(Ct);
      await new AclRepository(context, new UuidV7IdGenerator(TimeProvider.System)).AddAsync(
        bundle.Id, [new AccessEntry(TestPrincipals.AliceToken, AccessLevel.Manage, AclSource.UploadDefault)], Now, null, Ct);
      return new Seeded(bundle, [sheet]);
    }
  }

  // What the indexer does for a BundleIndexed message: every sheet of the bundle, with the bundle's current tokens and tags.
  private static async Task IndexAsync(PostgresTestDatabase database, OpenSearchSearchService search, params Seeded[] seeded)
  {
    await using (ScriniumDbContext context = database.CreateContext())
    {
      IReadOnlyList<Sheet> sheets = await new SheetRepository(context).GetByIdsAsync([.. seeded.SelectMany(s => s.Sheets).Select(s => s.Id)], Ct);
      Dictionary<Identity, Bundle> bundles = (await new BundleRepository(context).GetByIdsAsync([.. seeded.Select(s => s.Bundle.Id)], Ct)).ToDictionary(b => b.Id);
      SheetIndexEntries built = await new SheetIndexEntryBuilder(new SourceFileRepository(context), new SheetRepository(context)).BuildAsync([.. sheets], bundles, Ct);
      Assert.Empty(built.Problems);
      await search.UpdateAsync(TestBatches.Of(built.Entries.Values), Ct);
    }
  }

  private async Task SearchUntilAsync(OpenSearchSearchService search, IReadOnlyList<string> tokens, int total)
  {
    SheetSearchResult result = SheetSearchResult.Empty;
    bool reached = await Poll.UntilAsync(
      async () =>
      {
        result = await search.SearchSheetsAsync(Request(), tokens, Ct);
        return result.Total == total;
      },
      CommitWait,
      Ct);
    Assert.True(reached, "Search with " + string.Join(", ", tokens) + " still returns " + result.Total + " (wanted " + total + ") after " + CommitWait.TotalSeconds + " s.");
  }

  // The class's alias with the application's mapping behind it (EnsureSchemaAsync changes nothing after the first call).
  private async Task<HttpClient> ClientAsync()
  {
    OpenSearchTestIndex index = await _openSearch.IndexForAsync(GetType(), Ct);
    _index = index.Name;
    HttpClient client = index.CreateClient();
    try
    {
      await new OpenSearchIndexInitializer(client, _index, TimeProvider.System).EnsureSchemaAsync(Ct);
      return client;
    }
    catch
    {
      client.Dispose();
      throw;
    }
  }

  private sealed record Seeded(Bundle Bundle, IReadOnlyList<Sheet> Sheets);
}