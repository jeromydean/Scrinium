using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Scrinium.API.Endpoints;
using Scrinium.API.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

public sealed class SearchFacetsEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string FacetsPath = "/api/search/facets";

  private static readonly SheetFacetResult NoCounts = SheetFacetResult.Empty(HistogramInterval.Day);

  private readonly ScriniumApiFactory _factory;

  public SearchFacetsEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
    _factory.Search.Reset();
  }

  [Fact]
  public async Task Facets_NoToken_Returns401()
  {
    using (HttpResponseMessage response = await GetAsync(FacetsPath, token: null))
    {
      Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
  }

  [Fact]
  public async Task Facets_ServiceToken_Returns403AndDoesNotCount()
  {
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.ServiceClaims(ScriniumApiFactory.ServiceClientId));

    using (HttpResponseMessage response = await GetAsync(FacetsPath, token))
    {
      Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    VerifyNotCounted();
  }

  [Fact]
  public async Task Facets_Parameters_ReachTheFacetsRequest()
  {
    Guid type = Guid.NewGuid();
    Guid tag = Guid.NewGuid();
    List<SheetFacetRequest> calls = SetupFacets(NoCounts);

    string query = "?q=invoice&documentType=" + type + "&documentType=none&tag=" + tag + "&contentType=application%2Fpdf"
      + "&uploadedFrom=2026-01-01&uploadedTo=2026-03-31&tz=Europe%2FBerlin&tagLimit=5&uploaderLimit=7&authorLimit=9&authorName=Alex%20Morgan&offset=40&sort=doc_number_asc&pages=0";
    using (HttpResponseMessage response = await GetAsync(FacetsPath + query, DevUserToken()))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    SheetFacetRequest request = Assert.Single(calls);
    Assert.Equal("invoice", request.Query);
    Assert.Equal([type], request.Filters.DocumentTypeIds);
    Assert.True(request.Filters.IncludeUntyped);
    Assert.Equal([tag], request.Filters.TagIds);
    Assert.Equal(["application/pdf"], request.Filters.ContentTypes);
    Assert.Equal("Europe/Berlin", request.TimeZoneId);
    Assert.Equal(new UploadHistogramSpan(new DateOnly(2025, 12, 29), new DateOnly(2026, 4, 5), HistogramInterval.Week), request.Histogram);
    Assert.Equal((5, 7, 9), (request.TagLimit, request.UploaderLimit, request.AuthorLimit));
    Assert.Equal(["Alex Morgan"], request.Filters.AuthorNames);
    Assert.Equal(_factory.DevUserId.Value.ToString("D"), request.CallerPrincipalId);
  }

  // SEARCH-23
  [Fact]
  public async Task Facets_ExcludedValuesAndTagMode_ReachTheFacetsRequest()
  {
    Guid tag = Guid.NewGuid();
    List<SheetFacetRequest> calls = SetupFacets(NoCounts);

    using (HttpResponseMessage response = await GetAsync(FacetsPath + "?tag=" + tag + "&tagMode=all&excludeTag=none&excludeContentType=application%2Fpdf", DevUserToken()))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    SheetSearchFilters filters = Assert.Single(calls).Filters;
    Assert.Equal([tag], filters.TagIds);
    Assert.Equal(TagMatchMode.All, filters.TagMode);
    Assert.True(filters.Excluded.Untagged);
    Assert.Equal(["application/pdf"], filters.Excluded.ContentTypes);
  }

  [Fact]
  public async Task Facets_NoLimits_TenEach()
  {
    List<SheetFacetRequest> calls = SetupFacets(NoCounts);

    using (HttpResponseMessage response = await GetAsync(FacetsPath, DevUserToken()))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    SheetFacetRequest request = Assert.Single(calls);
    Assert.Equal((10, 10, 10), (request.TagLimit, request.UploaderLimit, request.AuthorLimit));
    Assert.Equal("UTC", request.TimeZoneId);
    Assert.Equal(HistogramInterval.Day, request.Histogram.Interval);
    Assert.Equal(29, request.Histogram.To.DayNumber - request.Histogram.From.DayNumber);
  }

  [Theory]
  [InlineData("?tagLimit=0", "tagLimit")]
  [InlineData("?tagLimit=201", "tagLimit")]
  [InlineData("?uploaderLimit=abc", "uploaderLimit")]
  [InlineData("?authorLimit=201", "authorLimit")]
  [InlineData("?tz=Mars%2FOlympus", "tz must be")]
  [InlineData("?tagMode=most", "tagMode must be")]
  [InlineData("?excludeTag=paid", "excludeTag values")]
  [InlineData("?uploadedFrom=2026-02-01&uploadedTo=2026-01-01", "uploadedFrom")]
  public async Task Facets_BadParameter_Returns400(string query, string expected)
  {
    using (HttpResponseMessage response = await GetAsync(FacetsPath + query, DevUserToken()))
    {
      Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
      Assert.Contains(expected, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    VerifyNotCounted();
  }

  [Fact]
  public async Task Facets_RoutedTags_CountedButNoFilterWhenOff()
  {
    Identity routed = await AddAccessTagRemovableByAsync(_factory.StaffToken);
    List<SheetFacetRequest> calls = SetupFacets(NoCounts);

    using (HttpResponseMessage response = await GetAsync(FacetsPath, DevUserToken()))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    SheetFacetRequest request = Assert.Single(calls);
    Assert.Contains(routed.Value, request.RoutedCountTagIds);
    Assert.Empty(request.Filters.RoutedTagIds);
  }

  [Fact]
  public async Task Facets_RoutedToMeOn_AlsoTheFilter()
  {
    Identity routed = await AddAccessTagRemovableByAsync(_factory.StaffToken);
    List<SheetFacetRequest> calls = SetupFacets(NoCounts);

    using (HttpResponseMessage response = await GetAsync(FacetsPath + "?routedToMe=true", DevUserToken()))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    SheetFacetRequest request = Assert.Single(calls);
    Assert.Contains(routed.Value, request.RoutedCountTagIds);
    Assert.Contains(routed.Value, request.Filters.RoutedTagIds);
  }

  [Fact]
  public async Task Facets_RoutedToMeWithoutRoutedTags_EmptyAnswerWithoutCounting()
  {
    string lonely = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(TestTokens.OtherUserSubject, "other", []));

    using (HttpResponseMessage response = await GetAsync(FacetsPath + "?routedToMe=true", lonely))
    using (JsonDocument body = await ReadAsync(response))
    {
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
      JsonElement root = body.RootElement;
      Assert.Equal(0, root.GetProperty("documentTypes").GetArrayLength());
      Assert.Equal(0, root.GetProperty("tags").GetArrayLength());
      Assert.Equal(0, root.GetProperty("untagged").GetInt64());
      Assert.Equal(JsonValueKind.Null, root.GetProperty("routedToMe").ValueKind);
      JsonElement me = Assert.Single(root.GetProperty("uploadedBy").EnumerateArray());
      Assert.True(me.GetProperty("isMe").GetBoolean());
      Assert.Equal("other", me.GetProperty("displayName").GetString());
      Assert.Equal(0, me.GetProperty("count").GetInt64());
      JsonElement buckets = root.GetProperty("uploaded").GetProperty("buckets");
      Assert.Equal(30, buckets.GetArrayLength());
      Assert.All(buckets.EnumerateArray(), b => Assert.Equal(0, b.GetProperty("count").GetInt64()));
    }

    VerifyNotCounted();
  }

  [Fact]
  public async Task Facets_Uploaders_NamesResolvedTheCallerMarkedAndUnknownIdsNamedUnknown()
  {
    string unknown = Guid.NewGuid().ToString("D");
    SetupFacets(NoCounts with
    {
      Uploaders = [new FacetCount(_factory.OtherUserId.Value.ToString("D"), 9), new FacetCount(_factory.DevUserId.Value.ToString("D"), 4), new FacetCount(unknown, 2)],
    });

    using (HttpResponseMessage response = await GetAsync(FacetsPath, DevUserToken()))
    using (JsonDocument body = await ReadAsync(response))
    {
      List<(string Name, bool IsMe, long Count)> uploaders = body.RootElement.GetProperty("uploadedBy").EnumerateArray()
        .Select(u => (u.GetProperty("displayName").GetString() ?? string.Empty, u.GetProperty("isMe").GetBoolean(), u.GetProperty("count").GetInt64()))
        .ToList();
      Assert.Equal([("other", false, 9L), ("user", true, 4L), (SearchEndpoints.UnknownUploader, false, 2L)], uploaders);
    }
  }

  [Fact]
  public async Task Facets_CallerNotAmongTheUploaders_AddedWithZero()
  {
    SetupFacets(NoCounts with { Uploaders = [new FacetCount(_factory.OtherUserId.Value.ToString("D"), 9)] });

    using (HttpResponseMessage response = await GetAsync(FacetsPath, DevUserToken()))
    using (JsonDocument body = await ReadAsync(response))
    {
      JsonElement[] uploaders = body.RootElement.GetProperty("uploadedBy").EnumerateArray().ToArray();
      Assert.Equal(2, uploaders.Length);
      Assert.Equal(_factory.DevUserId.Value.ToString("D"), uploaders[1].GetProperty("principalId").GetString());
      Assert.Equal("user", uploaders[1].GetProperty("displayName").GetString());
      Assert.True(uploaders[1].GetProperty("isMe").GetBoolean());
      Assert.Equal(0, uploaders[1].GetProperty("count").GetInt64());
    }
  }

  [Fact]
  public async Task Facets_Answer_HasTheDocumentedShape()
  {
    Guid type = Guid.NewGuid();
    Guid tag = Guid.NewGuid();
    SheetFacetResult result = new(
      [new FacetCount(null, 2), new FacetCount(type.ToString(), 5)],
      [new FacetCount("application/pdf", 7)],
      [new FacetCount(tag.ToString(), 3)],
      [],
      4,
      new UploadHistogram(HistogramInterval.Week, [new HistogramBucket(new DateOnly(2026, 12, 14), 6)]))
    {
      TookMs = 12,
      Untagged = 8,
      FileTypeGroups = [new FacetCount("pdf", 7)],
      Authors = [new FacetCount("Alex Morgan", 2)],
    };
    SetupFacets(result);

    using (HttpResponseMessage response = await GetAsync(FacetsPath + "?tz=Europe%2FBerlin", DevUserToken()))
    using (JsonDocument body = await ReadAsync(response))
    {
      JsonElement root = body.RootElement;
      Assert.Equal(
        ["documentTypes", "fileTypes", "tags", "uploadedBy", "routedToMe", "uploaded", "tookMs", "fileTypeGroups", "authors", "statuses", "statusCategories", "assignedTo", "documentDate", "due", "expires", "untagged"],
        root.EnumerateObject().Select(p => p.Name));
      Assert.Equal(
        "[{\"id\":\"" + type + "\",\"count\":5},{\"id\":null,\"count\":2}]",
        root.GetProperty("documentTypes").GetRawText());
      Assert.Equal("""[{"contentType":"application/pdf","count":7}]""", root.GetProperty("fileTypes").GetRawText());
      Assert.Equal("[{\"id\":\"" + tag + "\",\"count\":3}]", root.GetProperty("tags").GetRawText());
      Assert.Equal(4, root.GetProperty("routedToMe").GetInt64());
      Assert.Equal("""{"interval":"week","timeZone":"Europe/Berlin","buckets":[{"start":"2026-12-14","count":6}]}""", root.GetProperty("uploaded").GetRawText());
      Assert.Equal(12, root.GetProperty("tookMs").GetInt64());
      Assert.Equal(8, root.GetProperty("untagged").GetInt64());
      Assert.Equal("""[{"group":"pdf","count":7}]""", root.GetProperty("fileTypeGroups").GetRawText());
      Assert.Equal("""[{"name":"Alex Morgan","count":2}]""", root.GetProperty("authors").GetRawText());
    }
  }

  // WORK-1
  [Fact]
  public async Task Facets_StatusesAndAssignees_SumsCategoriesNamesPeopleAndAlwaysListsTheCaller()
  {
    Status received = Status.Create(Identity.FromGuid(Guid.NewGuid()), "Received " + Guid.NewGuid().ToString("N")[..8], StatusCategory.New, null, DateTimeOffset.UnixEpoch, _factory.DevUserId);
    Status booked = Status.Create(Identity.FromGuid(Guid.NewGuid()), "Booked " + Guid.NewGuid().ToString("N")[..8], StatusCategory.New, null, DateTimeOffset.UnixEpoch, _factory.DevUserId);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Statuses.AddRange(received, booked);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    _factory.Services.GetRequiredService<ListNameCache>().Invalidate();
    List<SheetFacetRequest> calls = SetupFacets(NoCounts with
    {
      Statuses = [new FacetCount(received.Id.ToString(), 3), new FacetCount(booked.Id.ToString(), 2), new FacetCount(null, 9)],
      Assignees = [new FacetCount(_factory.StaffGroupId.ToString(), 4), new FacetCount(_factory.OtherUserId.ToString(), 1), new FacetCount(null, 6)],
      DueDates = [new FacetCount("overdue", 5)],
    });

    using (HttpResponseMessage response = await GetAsync(FacetsPath + "?tz=UTC&assigneeLimit=6", DevUserToken()))
    using (JsonDocument body = await ReadAsync(response))
    {
      JsonElement root = body.RootElement;
      Assert.Equal(["new:5", "in_progress:0", "done:0", "canceled:0"], root.GetProperty("statusCategories").EnumerateArray().Select(c => c.GetProperty("category").GetString() + ":" + c.GetProperty("count").GetInt64()));
      Assert.Equal(JsonValueKind.Null, root.GetProperty("statuses")[2].GetProperty("id").ValueKind);
      List<JsonElement> assigned = root.GetProperty("assignedTo").EnumerateArray().ToList();
      Assert.Equal([true, false, false, false], assigned.Select(a => a.GetProperty("isMe").GetBoolean()));
      Assert.Equal([false, true, false, false], assigned.Select(a => a.GetProperty("isMyGroup").GetBoolean()));
      Assert.Equal(["user", "group", "user", null], assigned.Select(a => a.GetProperty("kind").GetString()));
      Assert.Equal([0L, 4L, 1L, 6L], assigned.Select(a => a.GetProperty("count").GetInt64()));
      Assert.Equal(JsonValueKind.Null, assigned[3].GetProperty("principalId").ValueKind);
      Assert.Equal("""[{"choice":"overdue","count":5}]""", root.GetProperty("due").GetRawText());
    }

    SheetFacetRequest request = Assert.Single(calls);
    Assert.Equal(6, request.AssigneeLimit);
    Assert.Contains(_factory.StaffGroupId.Value, request.CallerGroupIds);
    Assert.Equal(StatusCategory.New, request.Work?.Categories[received.Id.Value]);
  }

  [Fact]
  public async Task UsedFilters_SignedInAndService_AnswersTheCallersOrReturns403()
  {
    _factory.Search.Setup(s => s.GetUsedFiltersAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UsedFilters(true, false, true, false, true));

    using (HttpResponseMessage response = await GetAsync("/api/search/used-filters", DevUserToken()))
    using (HttpResponseMessage refused = await GetAsync("/api/search/used-filters", TestTokens.Create(_factory.SigningKey, TestTokens.ServiceClaims(ScriniumApiFactory.ServiceClientId))))
    {
      Assert.Equal("""{"status":true,"assignedTo":false,"documentDate":true,"due":false,"expires":true}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
      Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    _factory.Search.Verify(s => s.GetUsedFiltersAsync(It.Is<IEnumerable<string>>(t => t.Contains(_factory.DevUserToken)), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public void TodayIn_BerlinJustAfterMidnight_IsTheNextDay()
  {
    TimeZoneInfo berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    Assert.Equal(new DateOnly(2026, 12, 2), SearchEndpoints.TodayIn(new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero), berlin));
    Assert.Equal(new DateOnly(2026, 12, 1), SearchEndpoints.TodayIn(new DateTimeOffset(2026, 12, 1, 22, 30, 0, TimeSpan.Zero), berlin));
  }

  [Fact]
  public void FacetsDescription_Always_StatesTheModelAndLimits()
  {
    Assert.Contains("except its", SearchEndpoints.FacetsDescription, StringComparison.Ordinal);
    Assert.Contains("1 to 200", SearchEndpoints.FacetsDescription, StringComparison.Ordinal);
    Assert.Contains("exact number of documents", SearchEndpoints.FacetsDescription, StringComparison.Ordinal);
  }

  private List<SheetFacetRequest> SetupFacets(SheetFacetResult result)
  {
    List<SheetFacetRequest> calls = [];
    _factory.Search
      .Setup(s => s.GetFacetsAsync(It.IsAny<SheetFacetRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
      .Callback<SheetFacetRequest, IEnumerable<string>, CancellationToken>((request, _, _) => calls.Add(request))
      .ReturnsAsync(result);
    return calls;
  }

  private void VerifyNotCounted() =>
    _factory.Search.Verify(s => s.GetFacetsAsync(It.IsAny<SheetFacetRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()), Times.Never);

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

  private string DevUserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response) =>
    JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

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
}