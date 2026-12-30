using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Moq;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

public sealed class SearchEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string SearchPath = "/api/search";

  private readonly ScriniumApiFactory _factory;

  public SearchEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;

    // xUnit runs the tests of one class one at a time; start each with a clean mock.
    _factory.Search.Reset();
  }

  [Fact]
  public async Task Search_NoToken_Returns401()
  {
    HttpResponseMessage response = await GetAsync(SearchPath + "?q=invoice", token: null);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Search_ServiceToken_Returns403AndDoesNotSearch()
  {
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.ServiceClaims(ScriniumApiFactory.ServiceClientId));

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=invoice", token);

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    VerifyNotSearched();
  }

  [Fact]
  public async Task Search_DevUserToken_PassesClaimTokensQueryAndPaging()
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=acme%20invoice&offset=40&limit=10", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal("acme invoice", call.Query);
    Assert.Equal(_factory.DevUserCallerTokens().Order(StringComparer.Ordinal), call.Tokens.Order(StringComparer.Ordinal).ToArray());
    Assert.Equal(40, call.Offset);
    Assert.Equal(10, call.Limit);
  }

  [Fact]
  public async Task Search_NoParameters_SearchesBlankQueryWithOffset0Limit20()
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(SearchPath, DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(string.Empty, call.Query);
    Assert.Equal(0, call.Offset);
    Assert.Equal(20, call.Limit);
  }

  [Fact]
  public async Task Search_MaximumOffsetAndLimit_Returns200()
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(SearchPath + "?offset=10000&limit=100", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(10000, call.Offset);
    Assert.Equal(100, call.Limit);
  }

  [Fact]
  public async Task Search_Hits_ReturnsTotalNumberPageFileFactsSnippetPartsAndPlainGuidStrings()
  {
    DateTimeOffset uploadedAt = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
    (Guid bundleId, Guid secondSheetId) = await SeedBundleWithTwoSheetsAsync(uploadedAt);
    Guid unknownSheetId = Guid.NewGuid();
    Guid unknownBundleId = Guid.NewGuid();
    SheetSearchResult result = new(42,
    [
      new SheetSearchHit(Identity.FromGuid(secondSheetId), Identity.FromGuid(bundleId), 2048, 10423, "Invoice_2024-03.pdf", "application/pdf", uploadedAt,
        [new SearchSnippetPart("the ", false), new SearchSnippetPart("invoice", true)], "March invoice", "Alex Morgan", PageCount: 12),
      new SheetSearchHit(Identity.FromGuid(unknownSheetId), Identity.FromGuid(unknownBundleId), 1024, null),
    ]);
    SetupSearch(result);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=invoices&offset=5&limit=2", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      JsonElement root = body.RootElement;
      Assert.Equal(42, root.GetProperty("total").GetInt64());
      Assert.Equal(5, root.GetProperty("offset").GetInt32());
      Assert.Equal(2, root.GetProperty("limit").GetInt32());
      Assert.Collection(
        root.GetProperty("hits").EnumerateArray(),
        hit =>
        {
          Assert.Equal(JsonValueKind.String, hit.GetProperty("sheetId").ValueKind);
          Assert.Equal(secondSheetId, hit.GetProperty("sheetId").GetGuid());
          Assert.Equal(JsonValueKind.String, hit.GetProperty("bundleId").ValueKind);
          Assert.Equal(bundleId, hit.GetProperty("bundleId").GetGuid());
          Assert.Equal(2, hit.GetProperty("pageNumber").GetInt32());
          Assert.False(hit.TryGetProperty("rootId", out _));
          Assert.False(hit.TryGetProperty("sequenceNumber", out _));
          Assert.False(hit.TryGetProperty("position", out _));
          Assert.Equal(10423, hit.GetProperty("documentNumber").GetInt64());
          Assert.Equal("Invoice_2024-03.pdf", hit.GetProperty("fileName").GetString());
          Assert.Equal("application/pdf", hit.GetProperty("contentType").GetString());
          Assert.Equal(uploadedAt, hit.GetProperty("uploadedAt").GetDateTimeOffset());
          Assert.Equal("March invoice", hit.GetProperty("fileTitle").GetString());
          Assert.Equal("Alex Morgan", hit.GetProperty("fileAuthor").GetString());
          Assert.Equal(12, hit.GetProperty("pageCount").GetInt32());
          Assert.Collection(
            hit.GetProperty("snippet").EnumerateArray(),
            part =>
            {
              Assert.Equal("the ", part.GetProperty("text").GetString());
              Assert.False(part.GetProperty("match").GetBoolean());
            },
            part =>
            {
              Assert.Equal("invoice", part.GetProperty("text").GetString());
              Assert.True(part.GetProperty("match").GetBoolean());
            });
          Assert.False(hit.TryGetProperty("rootName", out _));
        },
        hit =>
        {
          Assert.Equal(unknownSheetId, hit.GetProperty("sheetId").GetGuid());
          Assert.Equal(unknownBundleId, hit.GetProperty("bundleId").GetGuid());
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("pageNumber").ValueKind);
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("documentNumber").ValueKind);
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("fileName").ValueKind);
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("uploadedAt").ValueKind);
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("snippet").ValueKind);
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("fileTitle").ValueKind);
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("fileAuthor").ValueKind);
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("pageCount").ValueKind);
        });
    }
  }

  [Theory]
  [InlineData("", 20)]
  [InlineData("&pages=0", 0)]
  [InlineData("&pages=1000", 1000)]
  public async Task Search_Pages_ReachesTheService(string parameter, int expected)
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=a" + parameter, DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(expected, call.MatchingPages);
  }

  [Fact]
  public async Task Search_MatchingSheets_ReturnsTheirPageNumbersInPageOrderWithCountAndTook()
  {
    // Sparse positions: 9000 is page 3.
    (Identity bundleId, Identity[] sheets) = await SeedBundleAsync(_factory.DevUserToken, 1024, 2048, 9000);
    SheetSearchResult result = new(1,
    [
      new SheetSearchHit(sheets[0], bundleId, 1024, 1,
        MatchingSheets: [new MatchingSheet(sheets[2], 9000), new MatchingSheet(sheets[0], 1024)],
        MatchingSheetCount: 25),
    ])
    {
      TookMs = 213,
      RoundTrip = TimeSpan.FromMilliseconds(240.6),
    };
    SetupSearch(result);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=invoice", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      JsonElement root = body.RootElement;
      Assert.False(root.TryGetProperty("matchingPageTotal", out _));
      Assert.Equal(213, root.GetProperty("tookMs").GetInt64());
      Assert.Equal(241, root.GetProperty("indexRoundTripMs").GetInt64());
      Assert.True(root.GetProperty("serverMs").GetInt64() >= 0);
      JsonElement hit = Assert.Single(root.GetProperty("hits").EnumerateArray().ToList());
      Assert.Equal(25, hit.GetProperty("matchingPageCount").GetInt64());
      Assert.Equal(
        [(sheets[0].Value, 1), (sheets[2].Value, 3)],
        hit.GetProperty("matchingPages").EnumerateArray().Select(p => (p.GetProperty("sheetId").GetGuid(), p.GetProperty("pageNumber").GetInt32())));
    }
  }

  [Fact]
  public async Task Search_MatchingSheetThatMovedToAnotherBundle_IsLeftOut()
  {
    string token = _factory.DevUserToken;
    (Identity bundleId, Identity[] sheets) = await SeedBundleAsync(token, 1024, 2048);
    (_, Identity[] moved) = await SeedBundleAsync(token, 1024);
    SetupSearch(new SheetSearchResult(1,
    [
      new SheetSearchHit(sheets[1], bundleId, 2048, 1,
        MatchingSheets: [new MatchingSheet(moved[0], 1536), new MatchingSheet(sheets[1], 2048), new MatchingSheet(Identity.FromGuid(Guid.NewGuid()), 4096)],
        MatchingSheetCount: 3),
    ]));

    JsonElement hit = await SingleHitAsync(SearchPath + "?q=invoice");

    Assert.Equal(2, hit.GetProperty("pageNumber").GetInt32());
    Assert.Equal([2], hit.GetProperty("matchingPages").EnumerateArray().Select(p => p.GetProperty("pageNumber").GetInt32()));
    Assert.Equal(3, hit.GetProperty("matchingPageCount").GetInt64());
  }

  [Fact]
  public async Task Search_HitWhoseBundleNoLongerGrantsTheCaller_GetsNoPageNumbers()
  {
    (Identity bundleId, Identity[] sheets) = await SeedBundleAsync("user_someone-else", 1024);
    SetupSearch(new SheetSearchResult(1,
    [
      new SheetSearchHit(sheets[0], bundleId, 1024, 1, MatchingSheets: [new MatchingSheet(sheets[0], 1024)], MatchingSheetCount: 1),
    ]));

    JsonElement hit = await SingleHitAsync(SearchPath + "?q=invoice");

    Assert.Equal(JsonValueKind.Null, hit.GetProperty("pageNumber").ValueKind);
    Assert.Empty(hit.GetProperty("matchingPages").EnumerateArray());
  }

  [Fact]
  public async Task Search_HitWithoutMatchingSheets_ReturnsNullPagesAndCount()
  {
    (Identity bundleId, Identity[] sheets) = await SeedBundleAsync(_factory.DevUserToken, 1024);
    SetupSearch(new SheetSearchResult(1, [new SheetSearchHit(sheets[0], bundleId, 1024, 1)]));

    HttpResponseMessage response = await GetAsync(SearchPath + "?pages=0", DevUserToken());

    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      JsonElement root = body.RootElement;
      Assert.Equal(0, root.GetProperty("tookMs").GetInt64());
      JsonElement hit = Assert.Single(root.GetProperty("hits").EnumerateArray().ToList());
      Assert.Equal(JsonValueKind.Null, hit.GetProperty("matchingPages").ValueKind);
      Assert.Equal(JsonValueKind.Null, hit.GetProperty("matchingPageCount").ValueKind);
    }
  }

  [Fact]
  public void Description_Always_ExplainsPagesScopeAndThatWordsMayBeOnDifferentPages()
  {
    Assert.Contains("`pages` (0 to 1000, default 20)", SearchEndpoints.Description, StringComparison.Ordinal);
    Assert.Contains("matchingPageCount", SearchEndpoints.Description, StringComparison.Ordinal);
    Assert.Contains("both words, on the same page or on different ones", SearchEndpoints.Description, StringComparison.Ordinal);
    Assert.Contains("`scope=page`", SearchEndpoints.Description, StringComparison.Ordinal);
  }

  private async Task<JsonElement> SingleHitAsync(string pathAndQuery)
  {
    HttpResponseMessage response = await GetAsync(pathAndQuery, DevUserToken());
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      return Assert.Single(body.RootElement.GetProperty("hits").EnumerateArray().ToList()).Clone();
    }
  }

  [Fact]
  public async Task Search_Filters_ReachTheServiceParsed()
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);
    string query = "?documentNumber=10423&documentNumber=7&contentType=" + Uri.EscapeDataString("application/pdf")
      + "&fileName=invoice&author=doe&createdFrom=2026-01-01&createdTo=2026-01-31&uploadedFrom=2026-12-01&uploadedTo=2026-12-20"
      + "&uploadedBy=alice&fileMeta=" + Uri.EscapeDataString("dept=a=b");

    HttpResponseMessage response = await GetAsync(SearchPath + query, DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    SheetSearchFilters filters = Assert.IsType<SheetSearchFilters>(call.Filters);
    Assert.Equal([10423L, 7L], filters.DocumentNumbers);
    Assert.Equal(["application/pdf"], filters.ContentTypes);
    Assert.Equal("invoice", filters.FileName);
    Assert.Equal("doe", filters.Author);
    Assert.Equal(new DateOnly(2026, 1, 1), filters.CreatedFrom);
    Assert.Equal(new DateOnly(2026, 1, 31), filters.CreatedTo);
    Assert.Equal(new DateOnly(2026, 12, 1), filters.UploadedFrom);
    Assert.Equal(new DateOnly(2026, 12, 20), filters.UploadedTo);
    Assert.Equal(["alice"], filters.UploadedBy);
    Assert.Equal([new MetadataEntry("dept", "a=b")], filters.FileMeta);
  }

  [Fact]
  public async Task Search_Sort_ReachesTheService()
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(SearchPath + "?sort=uploaded_asc", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(SearchSort.UploadedOldest, call.Sort);
  }

  [Theory]
  [InlineData("sort=newest")]
  [InlineData("createdFrom=2026-13-01")]
  [InlineData("uploadedFrom=2026-12-02&uploadedTo=2026-12-01")]
  [InlineData("fileMeta=no-equals")]
  [InlineData("documentNumber=0")]
  public async Task Search_InvalidFilter_Returns400FromTheParserAndDoesNotSearch(string queryString)
  {
    HttpResponseMessage response = await GetAsync(SearchPath + "?" + queryString, DevUserToken());

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    Assert.Contains(queryString.Split('=')[0], body, StringComparison.Ordinal);
    VerifyNotSearched();
  }

  [Theory]
  [InlineData("offset=-1")]
  [InlineData("offset=10001")]
  [InlineData("offset=1.5")]
  [InlineData("limit=0")]
  [InlineData("limit=101")]
  [InlineData("limit=abc")]
  [InlineData("pages=-1")]
  [InlineData("pages=1001")]
  [InlineData("pages=x")]
  public async Task Search_InvalidPaging_Returns400AndDoesNotSearch(string queryString)
  {
    HttpResponseMessage response = await GetAsync(SearchPath + "?" + queryString, DevUserToken());

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    VerifyNotSearched();
  }

  [Fact]
  public async Task Search_QueryOver500Characters_Returns400AndDoesNotSearch()
  {
    string longQuery = new('a', 501);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=" + Uri.EscapeDataString(longQuery), DevUserToken());

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    VerifyNotSearched();
  }

  private string DevUserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  // A bundle whose sheets sit at sparse positions 1024 and 2048: the second one is page 2.
  private async Task<(Guid BundleId, Guid SecondSheetId)> SeedBundleWithTwoSheetsAsync(DateTimeOffset uploadedAt)
  {
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());
    string contentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    long documentNumber = await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), documentNumber, uploadedAt, _factory.DevUserId);
    Sheet first = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 1024, sourceFileId, 0, uploadedAt, _factory.DevUserId);
    Sheet second = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 2048, sourceFileId, 1, uploadedAt, _factory.DevUserId);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.SourceFiles.Add(SourceFile.CreateOriginal(sourceFileId, "blob-" + sourceFileId, "Invoice.pdf", ContentTypes.Pdf, 100, contentHash, 2));
      db.Bundles.Add(bundle);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, _factory.DevUserToken, AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      db.Sheets.AddRange(first, second);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return (bundle.Id.Value, second.Id.Value);
  }

  // A bundle with one sheet per position, granted to the given token.
  private async Task<(Identity BundleId, Identity[] SheetIds)> SeedBundleAsync(string aclToken, params long[] positions)
  {
    DateTimeOffset uploadedAt = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());
    string contentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    long documentNumber = await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), documentNumber, uploadedAt, _factory.DevUserId);
    Sheet[] sheets = positions
      .Select((position, index) => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, sourceFileId, index, uploadedAt, _factory.DevUserId))
      .ToArray();
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.SourceFiles.Add(SourceFile.CreateOriginal(sourceFileId, "blob-" + sourceFileId, "Report.pdf", ContentTypes.Pdf, 100, contentHash, positions.Length));
      db.Bundles.Add(bundle);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, aclToken, AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      db.Sheets.AddRange(sheets);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return (bundle.Id, sheets.Select(s => s.Id).ToArray());
  }

  private SearchCall SetupSearch(SheetSearchResult result)
  {
    SearchCall call = new();
    _factory.Search
      .Setup(s => s.SearchSheetsAsync(It.IsAny<SheetSearchRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
      .Callback<SheetSearchRequest, IEnumerable<string>, CancellationToken>((request, tokens, _) =>
      {
        call.Query = request.Query;
        call.Tokens = tokens.ToArray();
        call.Offset = request.Offset;
        call.Limit = request.Limit;
        call.Filters = request.Filters;
        call.Sort = request.Sort;
        call.MatchingPages = request.MatchingPages;
      })
      .ReturnsAsync(result);
    return call;
  }

  private void VerifyNotSearched()
  {
    _factory.Search.Verify(
      s => s.SearchSheetsAsync(It.IsAny<SheetSearchRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()),
      Times.Never);
  }

  [Theory]
  [InlineData("Solr")]
  [InlineData("edismax")]
  [InlineData("OpenSearch")]
  [InlineData("simple_query_string")]
  public void Description_Always_DoesNotNameTheSearchEngineOrItsParser(string engineTerm)
  {
    Assert.DoesNotContain(engineTerm, SearchEndpoints.Description, StringComparison.OrdinalIgnoreCase);
  }

  [Fact]
  public void Description_Always_StatesTheLeftToRightAndStopWordRules()
  {
    Assert.Contains("read left to", SearchEndpoints.Description, StringComparison.Ordinal);
    Assert.Contains("are ignored", SearchEndpoints.Description, StringComparison.Ordinal);
  }

  // SEARCH-23
  [Fact]
  public async Task Search_ExcludedValuesAndTagMode_ReachTheSearch()
  {
    Guid tag = Guid.NewGuid();
    SearchCall call = SetupSearch(new SheetSearchResult(0, []));

    using (HttpResponseMessage response = await GetAsync("/api/search?tag=" + tag + "&tagMode=all&excludeTag=none&excludeUploadedBy=p-1", DevUserToken()))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    SheetSearchFilters? filters = call.Filters;
    Assert.Equal([tag], filters?.TagIds);
    Assert.Equal(TagMatchMode.All, filters?.TagMode);
    Assert.True(filters?.Excluded.Untagged);
    Assert.Equal(["p-1"], filters?.Excluded.UploadedBy);
  }

  [Fact]
  public async Task Search_RoutedToMe_FiltersOnTheAccessTagsTheCallersGroupsMayRemove()
  {
    Identity routed = await AddAccessTagRemovableByAsync(_factory.StaffToken);
    Identity elsewhere = await AddAccessTagRemovableByAsync(PrincipalTokens.ForGroup(Identity.FromGuid(Guid.NewGuid())));
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    using (HttpResponseMessage response = await GetAsync(SearchPath + "?routedToMe=true", DevUserToken()))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    Assert.NotNull(call.Filters);
    Assert.Contains(routed.Value, call.Filters.RoutedTagIds);
    Assert.DoesNotContain(elsewhere.Value, call.Filters.RoutedTagIds);
  }

  [Fact]
  public async Task Search_RoutedToMeWithoutDelegatedTags_IsAnEmptyResultWithoutSearching()
  {
    string lonely = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(TestTokens.OtherUserSubject, "other", []));

    using (HttpResponseMessage response = await GetAsync(SearchPath + "?routedToMe=true", lonely))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
      using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
      {
        Assert.Equal((0, 0), (body.RootElement.GetProperty("total").GetInt32(), body.RootElement.GetProperty("hits").GetArrayLength()));
      }
    }

    VerifyNotSearched();
  }

  private async Task<Identity> AddAccessTagRemovableByAsync(string groupToken)
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Tags.Add(Tag.Create(id, "Routed " + Guid.NewGuid().ToString("N")[..8], TagColor.Teal, null, DateTimeOffset.UnixEpoch, _factory.DevUserId, TagKind.Access));
      db.AccessTagDelegations.Add(AccessTagDelegationEntry.Create(id, groupToken, AccessTagRight.Remove));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return id;
  }

  private async Task<HttpResponseMessage> GetAsync(string pathAndQuery, string? token)
  {
    HttpClient client = _factory.CreateClient();
    using (HttpRequestMessage request = new(HttpMethod.Get, pathAndQuery))
    {
      if (token is not null)
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      }

      return await client.SendAsync(request);
    }
  }

  /// <summary>The arguments the endpoint passed to the mocked search.</summary>
  private sealed class SearchCall
  {
    public string? Query { get; set; }

    public string[] Tokens { get; set; } = [];

    public int Offset { get; set; } = -1;

    public int Limit { get; set; } = -1;

    public SheetSearchFilters? Filters { get; set; }

    public SearchSort? Sort { get; set; }

    public int MatchingPages { get; set; } = -1;
  }
}