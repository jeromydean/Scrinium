using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Containers.Tests;

// OpenSearchIndexInitializer and OpenSearchSearchService's writes on a real node: the
// strict mapping, the file name analyzer, per-item bulk failures, and how exact the bundle counts are. Each test works on its own index (the class's name plus a suffix).
public sealed class OpenSearchIndexTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 30, 0, TimeSpan.Zero);

  private readonly OpenSearchFixture _openSearch;

  public OpenSearchIndexTests(OpenSearchFixture openSearch)
  {
    _openSearch = openSearch;
  }

  [ContainerFact]
  public async Task EnsureSchemaAsync_NoIndex_CreatesAConcreteIndexBehindTheAliasStrictWithRoutingRequiredAndEveryField()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (HttpClient client, string index) = await NewIndexAsync(ct);
    using (client)
    {
      await Initializer(client, index).EnsureSchemaAsync(ct);

      OpenSearchIndexAdmin admin = new(client, index);
      string? live = await admin.GetLiveIndexAsync(ct);
      Assert.Equal(SearchIndexNames.Concrete(index, Now), live);

      JsonNode mappings = await GetMappingsAsync(client, index, ct);
      Assert.Equal("strict", mappings["dynamic"]?.GetValue<string>());
      Assert.True(mappings["_routing"]?["required"]?.GetValue<bool>());
      JsonObject properties = Assert.IsType<JsonObject>(mappings["properties"]);
      Assert.All(OpenSearchMapping.Fields, f => Assert.True(f.Matches(Assert.IsType<JsonObject>(properties[f.Name])), f.Name));
    }
  }

  [ContainerFact]
  public async Task EnsureSchemaAsync_ConcreteIndexWithTheAliasName_ThrowsSayingResetTheDevStack()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (HttpClient client, string index) = await NewIndexAsync(ct);
    using (client)
    {
      await CreateIndexAsync(client, index, new JsonObject { [OpenSearchFields.BundleIdField] = new JsonObject { ["type"] = "keyword" } }, ct);

      InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Initializer(client, index).EnsureSchemaAsync(ct));

      Assert.Contains("Reset the dev stack", ex.Message, StringComparison.Ordinal);
    }
  }

  [ContainerFact]
  public async Task EnsureSchemaAsync_IndexLacksAField_AddsItAndKeepsTheOthers()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (HttpClient client, string index) = await NewIndexAsync(ct);
    using (client)
    {
      await CreateIndexAsync(client, index + "-20260101000000", new JsonObject { [OpenSearchFields.BundleIdField] = new JsonObject { ["type"] = "keyword" } }, ct, alias: index);

      await Initializer(client, index).EnsureSchemaAsync(ct);

      JsonObject properties = Assert.IsType<JsonObject>((await GetMappingsAsync(client, index, ct))["properties"]);
      Assert.Equal("keyword", properties[OpenSearchFields.AccessTokensField]?["type"]?.GetValue<string>());
      Assert.Equal(OpenSearchMapping.PageTextAnalyzer, properties[OpenSearchFields.PageTextField]?["analyzer"]?.GetValue<string>());
    }
  }

  [ContainerFact]
  public async Task EnsureSchemaAsync_FieldWithAnotherType_ThrowsSearchMappingOutOfDateException()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (HttpClient client, string index) = await NewIndexAsync(ct);
    using (client)
    {
      // What schemaless guessing would do: bundle_id as text, which collapse can't use.
      await CreateIndexAsync(client, index + "-20260101000000", new JsonObject { [OpenSearchFields.BundleIdField] = new JsonObject { ["type"] = "text" } }, ct, alias: index);

      SearchMappingOutOfDateException ex = await Assert.ThrowsAsync<SearchMappingOutOfDateException>(() => Initializer(client, index).EnsureSchemaAsync(ct));

      Assert.Equal(OpenSearchFields.BundleIdField, ex.Field);
    }
  }

  [ContainerFact]
  public async Task Analyze_FileNameAnalyzer_SplitsAtFileNameSeparatorsAndFoldsAccents()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (HttpClient client, string index) = await NewIndexAsync(ct);
    using (client)
    {
      await Initializer(client, index).EnsureSchemaAsync(ct);
      string body = JsonSerializer.Serialize(new { analyzer = OpenSearchMapping.FileNameAnalyzer, text = "Café_Invoice 2024-03 (copy) [v2].PDF" });

      using (StringContent content = new(body, Encoding.UTF8, "application/json"))
      using (HttpResponseMessage response = await client.PostAsync(Uri.EscapeDataString(index) + "/_analyze", content, ct))
      {
        response.EnsureSuccessStatusCode();
        using (JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)))
        {
          List<string?> tokens = doc.RootElement.GetProperty("tokens").EnumerateArray().Select(t => t.GetProperty("token").GetString()).ToList();
          Assert.Equal(["cafe", "invoice", "2024", "03", "copy", "v2", "pdf"], tokens);
        }
      }
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_IndexRejectsOneItem_ThrowsHttpRequestExceptionNamingIt()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (HttpClient client, string index) = await NewIndexAsync(ct);
    using (client)
    {
      // A strict index that maps every field but the page text: the sheet without text is written, the
      // sheet with text is refused with 400 inside a 200 response.
      JsonObject fields = new();
      foreach (OpenSearchFieldMapping field in OpenSearchMapping.Fields.Where(f => f.Name is not OpenSearchFields.PageTextField and not OpenSearchFields.TextSourceField))
      {
        fields[field.Name] = field.ToJson();
      }

      await CreateIndexAsync(client, index, fields, ct);
      (Bundle bundle, SheetIndexEntry withText) = CreateBundle("user_x");
      Sheet bare = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First * 2, withText.OriginalFile.Id, 1, UploadedAt, TestPrincipals.Alice);
      SheetIndexEntry withoutText = withText with { Sheet = bare };
      OpenSearchSearchService service = TestSearchService.Create(client, index);

      HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => service.UpdateAsync(new SearchIndexBatch([withoutText, withText], [], []), ct));

      Assert.Contains("1 of 2", ex.Message, StringComparison.Ordinal);
      Assert.Contains(OpenSearchDocumentIds.ForSheet(bundle.Id, withText.Sheet.Id), ex.Message, StringComparison.Ordinal);
    }
  }

  [ContainerFact]
  public async Task UpdateAsync_DeleteOfDocumentsThatDontExist_Succeeds()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (HttpClient client, string index) = await NewIndexAsync(ct);
    using (client)
    {
      await Initializer(client, index).EnsureSchemaAsync(ct);
      OpenSearchSearchService service = TestSearchService.Create(client, index);
      Identity bundleId = Identity.FromGuid(Guid.NewGuid());

      await service.UpdateAsync(new SearchIndexBatch([], [new SheetDocumentKey(bundleId, Identity.FromGuid(Guid.NewGuid()))], [bundleId]), ct);
    }
  }

  // The total counts entries, exactly (SEARCH-24); a search within one page still counts bundles with cardinality, and this
  // is how far that is off (SEARCH-12a). One sheet and one entry per bundle, written as raw bulk documents with only the
  // fields the search reads, so loading 200,000 bundles stays quick.
  [ContainerFact]
  public Task SearchSheetsAsync_1000Bundles_TotalIsExactAndTheSheetCountAlmost() => AssertTotalAsync(1_000);

  [ContainerFact]
  public Task SearchSheetsAsync_50000Bundles_TotalIsExactAndTheSheetCountWithinTheCardinalityError() => AssertTotalAsync(50_000);

  [ContainerFact]
  public Task SearchSheetsAsync_200000Bundles_TotalIsExactAndTheSheetCountWithinTheCardinalityError() => AssertTotalAsync(200_000);

  private async Task AssertTotalAsync(int bundles)
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    (HttpClient client, string index) = await NewIndexAsync(ct);
    using (client)
    {
      client.Timeout = TimeSpan.FromMinutes(5);
      await new OpenSearchIndexInitializer(client, index, new FakeTimeProvider(Now), refreshInterval: "-1").EnsureSchemaAsync(ct);
      string token = "user_count";
      await LoadSheetsAsync(client, index, bundles, token, ct);
      OpenSearchSearchService service = TestSearchService.Create(client, index);

      SheetSearchRequest request = new(string.Empty, 0, 10, SheetSearchFilters.None);
      SheetSearchResult exact = await service.SearchSheetsAsync(request, [token], ct);
      Assert.Equal((bundles, 10), (exact.Total, exact.Hits.Count));

      SheetSearchResult result = await service.SearchSheetsAsync(request with { WithinOnePage = true }, [token], ct);

      double error = (result.Total - bundles) / (double)bundles;
      TestContext.Current.TestOutputHelper?.WriteLine(
        "cardinality: " + bundles + " bundles counted as " + result.Total + " (" + error.ToString("P3", System.Globalization.CultureInfo.InvariantCulture) + ")");
      if (bundles <= OpenSearchSearchService.CardinalityPrecisionThreshold)
      {
        // Below the precision threshold the count is close to exact; OpenSearch documents no hard guarantee.
        Assert.InRange(Math.Abs(error), 0, 0.001);
      }
      else
      {
        // "Within 6% in most other cases" (OpenSearch docs); far closer in practice with the maximum threshold.
        Assert.InRange(Math.Abs(error), 0, 0.06);
      }

      Assert.Equal(10, result.Hits.Count);
    }
  }

  private static async Task LoadSheetsAsync(HttpClient client, string index, int bundles, string token, CancellationToken ct)
  {
    const int BatchSize = 10_000;
    string path = Uri.EscapeDataString(index);
    for (int start = 0; start < bundles; start += BatchSize)
    {
      StringBuilder body = new();
      for (int i = start; i < Math.Min(bundles, start + BatchSize); i++)
      {
        string bundleId = Guid.NewGuid().ToString();
        string sheetId = Guid.NewGuid().ToString();
        foreach ((string id, string kind) in new[] { (bundleId + "!" + sheetId, OpenSearchFields.EntryKindSheet), (bundleId + "!bundle", OpenSearchFields.EntryKindBundle) })
        {
          body.Append(JsonSerializer.Serialize(new { index = new Dictionary<string, string> { ["_id"] = id, ["routing"] = bundleId } })).Append('\n');
          body.Append(JsonSerializer.Serialize(new Dictionary<string, object>
          {
            [OpenSearchFields.IdField] = id,
            [OpenSearchFields.EntryKindField] = kind,
            [OpenSearchFields.SheetIdField] = sheetId,
            [OpenSearchFields.BundleIdField] = bundleId,
            [OpenSearchFields.PositionField] = SheetPositions.First,
            [OpenSearchFields.AccessTokensField] = new[] { token },
          })).Append('\n');
        }
      }

      using (StringContent content = new(body.ToString(), Encoding.UTF8, "application/x-ndjson"))
      using (HttpResponseMessage response = await client.PostAsync(path + "/_bulk", content, ct))
      {
        response.EnsureSuccessStatusCode();
        OpenSearchBulk.ThrowIfAnyItemFailed(await response.Content.ReadAsStringAsync(ct));
      }
    }

    using (HttpResponseMessage refresh = await client.PostAsync(path + "/_refresh", null, ct))
    {
      refresh.EnsureSuccessStatusCode();
    }
  }

  private static OpenSearchIndexInitializer Initializer(HttpClient client, string alias) => new(client, alias, new FakeTimeProvider(Now));

  // A client for the node and a fresh index name of this class; the index doesn't exist yet.
  private async Task<(HttpClient Client, string Index)> NewIndexAsync(CancellationToken ct)
  {
    OpenSearchTestIndex classIndex = await _openSearch.IndexForAsync(GetType(), ct);
    return (classIndex.CreateClient(), classIndex.Name + "_" + Guid.NewGuid().ToString("N")[..8]);
  }

  // A strict index with the application's settings (analyzers included) but only the given fields,
  // created by hand (not by the initializer).
  private static async Task CreateIndexAsync(HttpClient client, string index, JsonObject properties, CancellationToken ct, string? alias = null)
  {
    JsonObject body = OpenSearchMapping.BuildCreateIndexBody();
    body["mappings"] = new JsonObject { ["dynamic"] = "strict", ["properties"] = properties };
    if (alias is not null)
    {
      body["aliases"] = new JsonObject { [alias] = new JsonObject() };
    }

    using (StringContent content = new(body.ToJsonString(), Encoding.UTF8, "application/json"))
    using (HttpResponseMessage response = await client.PutAsync(Uri.EscapeDataString(index), content, ct))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
  }

  private static async Task<JsonNode> GetMappingsAsync(HttpClient client, string index, CancellationToken ct)
  {
    // Keyed by the concrete index, also when asked through the alias.
    JsonObject? root = JsonNode.Parse(await client.GetStringAsync(Uri.EscapeDataString(index) + "/_mapping", ct)) as JsonObject;
    JsonNode? mappings = root is { Count: 1 } ? root.First().Value?["mappings"] : null;
    Assert.NotNull(mappings);
    return mappings;
  }

  private static (Bundle Bundle, SheetIndexEntry Sheet) CreateBundle(string token)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, UploadedAt, TestPrincipals.Alice);
    bundle.SetAccess(AccessEntry.ForTokens([token], AccessLevel.Manage, AclSource.Person));
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 100, new string('a', SourceFile.ContentHashLength), 1);
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First, file.Id, 0, UploadedAt, TestPrincipals.Alice);
    sheet.SetPageText("page text", PageTextSource.TextLayer);
    return (bundle, new SheetIndexEntry(sheet, bundle.DocumentNumber, file, [], bundle.AllowedAccessTokens));
  }
}