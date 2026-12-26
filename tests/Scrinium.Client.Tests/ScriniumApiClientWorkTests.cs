using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// WORK-1: statuses, assignees and dates in the API client.
public sealed class ScriniumApiClientWorkTests
{
  private static readonly Guid First = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid Second = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c2");
  private static readonly Guid StatusId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1");
  private static readonly Guid Dana = Guid.Parse("0198a3b4-0000-7000-8000-0000000000e2");

  [Fact]
  public async Task SearchAsync_WorkFiltersAndDueSort_AreSent()
  {
    RecordingHttpMessageHandler handler = new("""{"total":0,"from":0,"size":50,"hits":[]}""");
    SearchFilters filters = new()
    {
      StatusIds = [StatusId],
      StatusCategories = [StatusCategories.InProgress, StatusCategories.Done],
      IncludeNoStatus = true,
      AssignedTo = [Dana.ToString()],
      IncludeUnassigned = true,
      Due = new DaySelection(DayChoiceNames.Overdue),
      Expires = new DaySelection(DayChoiceNames.None),
      DocumentDate = new DaySelection(null, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)),
    };

    await Client(handler).SearchAsync("", filters, SearchSort.DueAscending, 0, 50, TestContext.Current.CancellationToken);

    string query = Assert.Single(handler.Requests).Uri.Query;
    string[] parts = query.TrimStart('?').Split('&');
    Assert.All(
      [
        "status=" + StatusId,
        "status=none",
        "statusCategory=in_progress",
        "statusCategory=done",
        "assignedTo=" + Dana,
        "assignedTo=none",
        "due=overdue",
        "expires=none",
        "documentDateFrom=2026-01-01",
        "documentDateTo=2026-01-31",
        "sort=due_asc",
      ],
      part => Assert.Contains(part, parts));
  }

  [Fact]
  public async Task SearchAsync_HitWithWork_IsRead()
  {
    RecordingHttpMessageHandler handler = new("""
      {"total":1,"from":0,"size":50,"hits":[{"sheetId":"0198a3b4-0000-7000-8000-0000000000c1","bundleId":"0198a3b4-0000-7000-8000-0000000000c1","pageNumber":1,"documentNumber":7,
       "status":{"id":"0198a3b4-0000-7000-8000-0000000000d1","name":"In review","category":"in_progress"},
       "assignedTo":{"id":"0198a3b4-0000-7000-8000-0000000000e2","kind":"user","displayName":"Dana Smith"},
       "documentDate":"2026-11-30","dueDate":"2026-12-31","expiresDate":null}]}
      """);

    SearchPage page = await Client(handler).SearchAsync("", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    SearchHit hit = Assert.Single(page.Hits);
    Assert.Equal(new HitStatus(StatusId, "In review", StatusCategories.InProgress), hit.Status);
    Assert.Equal(new HitAssignee(Dana, "user", "Dana Smith"), hit.AssignedTo);
    Assert.Equal((new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 31), null), (hit.DocumentDate, hit.DueDate, hit.ExpiresDate));
  }

  [Fact]
  public async Task GetSearchFacetsAsync_WorkCounts_AreRead()
  {
    RecordingHttpMessageHandler handler = new("""
      {"documentTypes":[],"fileTypes":[],"tags":[],"uploadedBy":[],"routedToMe":null,"uploaded":{"interval":"day","buckets":[]},"tookMs":3,
       "statuses":[{"id":null,"count":9}],"statusCategories":[{"category":"done","count":4}],
       "assignedTo":[{"principalId":null,"kind":null,"displayName":null,"isMe":false,"isMyGroup":false,"count":5}],
       "due":[{"choice":"overdue","count":2}],"expires":[{"choice":"expired","count":1}],"documentDate":[{"choice":"this_year","count":8}]}
      """);

    SearchFacets facets = await Client(handler).GetSearchFacetsAsync("", SearchFilters.None, new FacetLimits(10, 10, 10), TestContext.Current.CancellationToken);

    Assert.Equal([new FacetStatus(null, 9)], facets.Statuses);
    Assert.Equal([new FacetStatusCategory("done", 4)], facets.StatusCategories);
    Assert.Equal(5, Assert.Single(facets.AssignedTo ?? []).Count);
    Assert.Equal([new FacetDayChoice("overdue", 2)], facets.Due);
    Assert.Equal([new FacetDayChoice("expired", 1)], facets.Expires);
    Assert.Equal([new FacetDayChoice("this_year", 8)], facets.DocumentDate);
  }

  [Fact]
  public async Task GetUsedFiltersAsync_Answer_IsRead()
  {
    RecordingHttpMessageHandler handler = new("""{"status":true,"assignedTo":false,"documentDate":true,"due":true,"expires":false}""");

    UsedFilters used = await Client(handler).GetUsedFiltersAsync(TestContext.Current.CancellationToken);

    Assert.Equal(new UsedFilters(true, false, true, true, false), used);
    Assert.Equal("/api/search/used-filters", Assert.Single(handler.Requests).Uri.AbsolutePath);
  }

  [Fact]
  public async Task SearchAssigneesAsync_Query_IsEscapedAndTheAnswerRead()
  {
    RecordingHttpMessageHandler handler = new("""
      [{"id":"0198a3b4-0000-7000-8000-0000000000e2","kind":"user","displayName":"Dana Smith","isMe":true,"mayOpen":false}]
      """);

    IReadOnlyList<BundleAssignee> found = await Client(handler).SearchAssigneesAsync(First, "da&na", 20, TestContext.Current.CancellationToken);

    Assert.Equal([new BundleAssignee(Dana, "user", "Dana Smith", true, false)], found);
    Uri uri = Assert.Single(handler.Requests).Uri;
    Assert.Equal("/api/bundles/" + First + "/assignees", uri.AbsolutePath);
    Assert.Contains("query=da%26na", uri.AbsoluteUri, StringComparison.Ordinal);
  }

  [Fact]
  public async Task ChangePropertiesAsync_DueDate_PostsItAndReadsThePreviousValues()
  {
    BodyHandler handler = new("""
      {"results":[
        {"bundleId":"0198a3b4-0000-7000-8000-0000000000c1","outcome":"changed","previous":{"dueDate":null},"reason":null},
        {"bundleId":"0198a3b4-0000-7000-8000-0000000000c2","outcome":"forbidden","previous":null,"reason":"You need Write on this document"}],"mayNotOpen":1}
      """);

    BulkPropertiesAnswer answer = await Client(handler).ChangePropertiesAsync([First, Second], BundlePropertiesChange.ForDueDate(new DateOnly(2026, 12, 31)), TestContext.Current.CancellationToken);

    Assert.Equal("/api/bundles/properties", handler.Path);
    JsonObject body = Assert.IsType<JsonObject>(JsonNode.Parse(handler.Body ?? "{}"));
    Assert.Equal("2026-12-31", (string?)body["dueDate"]);
    Assert.False(body.ContainsKey("statusId"));
    Assert.Equal(1, answer.MayNotOpen);
    Assert.Equal(BundlePropertiesChange.ForDueDate(null), answer.Results[0].Previous);
    Assert.Equal((BulkOutcome.Forbidden, "You need Write on this document"), (answer.Results[1].Outcome, answer.Results[1].Reason));
  }

  [Fact]
  public async Task ChangePropertiesAsync_ClearAssignee_SendsNull()
  {
    BodyHandler handler = new("""{"results":[],"mayNotOpen":0}""");

    await Client(handler).ChangePropertiesAsync([First], BundlePropertiesChange.ForAssignee(null), TestContext.Current.CancellationToken);

    JsonObject body = Assert.IsType<JsonObject>(JsonNode.Parse(handler.Body ?? "{}"));
    Assert.True(body.ContainsKey("assignedToId"));
    Assert.Null(body["assignedToId"]);
  }

  [Fact]
  public async Task CreateAdminListEntryAsync_StatusAndType_SendTheirOwnFields()
  {
    const string Entry = """{"id":"0198a3b4-0000-7000-8000-0000000000d1","name":"Approved","color":null,"description":null,"archived":false,"documents":0,"createdAt":"2026-12-23T10:00:00Z","createdBy":null,"category":"done","documentTypes":2}""";
    BodyHandler handler = new(Entry);

    AdminListEntry created = await Client(handler).CreateAdminListEntryAsync(MetadataListKind.Statuses, new ListEntryChange("Approved", null, null, StatusCategories.Done), TestContext.Current.CancellationToken);

    Assert.Equal("/api/admin/statuses", handler.Path);
    Assert.Equal("done", (string?)JsonNode.Parse(handler.Body ?? "{}")?["category"]);
    Assert.Equal((StatusCategories.Done, 2), (created.Category, created.DocumentTypes));

    await Client(handler).CreateAdminListEntryAsync(MetadataListKind.DocumentTypes, new ListEntryChange("Invoice", null, null, StatusIds: [StatusId]), TestContext.Current.CancellationToken);
    JsonArray ids = Assert.IsType<JsonArray>(JsonNode.Parse(handler.Body ?? "{}")?["statusIds"]);
    Assert.Equal([StatusId.ToString()], ids.Select(i => (string?)i));
  }

  private static ScriniumApiClient Client(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = new Uri("http://api.test/") }, new FakeTimeProvider());

  // Records the last request's path and body.
  private sealed class BodyHandler(string responseBody) : HttpMessageHandler
  {
    public string? Path { get; private set; }

    public string? Body { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      Path = request.RequestUri?.AbsolutePath;
      Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
      return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(responseBody, System.Text.Encoding.UTF8, "application/json") };
    }
  }
}