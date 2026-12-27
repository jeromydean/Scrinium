using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

public class ScriniumApiClientTests
{
  private const string EmptyPage = """{"total":0,"offset":0,"limit":50,"hits":[]}""";
  private const string AcceptedJson = """{"jobId":"33333333-3333-3333-3333-333333333333","bundleId":"44444444-4444-4444-4444-444444444444","documentNumber":10423}""";

  private const string BundleJson = """
    {"bundleId":"55555555-5555-5555-5555-555555555555","documentNumber":10423,"sheets":[
      {"sheetId":"55555555-5555-5555-5555-555555555555","pageNumber":1},
      {"sheetId":"66666666-6666-6666-6666-666666666666","pageNumber":2}]}
    """;

  private static readonly Uri Api = new("http://api.test/");

  private static readonly Guid BundleGuid = Guid.Parse("55555555-5555-5555-5555-555555555555");

  private static readonly DateTimeOffset Start = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

  [Theory]
  [InlineData(HttpStatusCode.OK, ApiStatus.Reachable)]
  [InlineData(HttpStatusCode.Unauthorized, ApiStatus.SignInRequired)]
  [InlineData(HttpStatusCode.Forbidden, ApiStatus.Error)]
  [InlineData(HttpStatusCode.InternalServerError, ApiStatus.Error)]
  public async Task ProbeAsync_StatusCode_MapsToApiStatus(HttpStatusCode statusCode, ApiStatus expected)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(statusCode: statusCode));

    Assert.Equal(expected, await client.ProbeAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProbeAsync_Always_GetsOneSearchResultFromTheBaseAddress()
  {
    RecordingHttpMessageHandler handler = new(statusCode: HttpStatusCode.Unauthorized);

    await CreateClient(handler).ProbeAsync(TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("http://api.test/api/search?limit=1", uri.ToString());
  }

  [Fact]
  public async Task ProbeAsync_ConnectionFails_ReturnsUnreachable()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new HttpRequestException("connection refused")));

    Assert.Equal(ApiStatus.Unreachable, await client.ProbeAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProbeAsync_Timeout_ReturnsUnreachable()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("timed out")));

    Assert.Equal(ApiStatus.Unreachable, await client.ProbeAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProbeAsync_CallerCancels_ThrowsOperationCanceledException()
  {
    // A real handler throws TaskCanceledException when the token is cancelled; unlike a timeout,
    // the caller's own cancellation must not be reported as Unreachable.
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("cancelled")));
    using (CancellationTokenSource cts = new())
    {
      await cts.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ProbeAsync(cts.Token));
    }
  }

  [Fact]
  public void Constructor_NullHttpClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new ScriniumApiClient(null!, TimeProvider.System)); // null! tests the guard.
  }

  [Fact]
  public async Task SearchAsync_QueryWithReservedAndNonAsciiCharacters_EscapesTheQueryString()
  {
    RecordingHttpMessageHandler handler = new(EmptyPage);

    await CreateClient(handler).SearchAsync("a&b c ü", SearchFilters.None, SearchSort.Relevance, 50, 50, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("http://api.test/api/search?q=a%26b%20c%20%C3%BC&offset=50&limit=50", uri.AbsoluteUri);
  }

  [Fact]
  public async Task SearchAsync_LocalTimeZone_SentAsIanaTz()
  {
    RecordingHttpMessageHandler handler = new(EmptyPage);
    FakeTimeProvider time = new(Start);
    time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"));

    await CreateClient(handler, time).SearchAsync(string.Empty, new SearchFilters { UploadedFrom = new DateOnly(2026, 12, 2) }, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal("http://api.test/api/search?q=&offset=0&limit=50&uploadedFrom=2026-12-02&tz=Europe%2FBerlin", Assert.Single(handler.Requests).Uri.AbsoluteUri);
  }

  [Fact]
  public async Task SearchAsync_EmptyQuery_SendsAnEmptyQ()
  {
    RecordingHttpMessageHandler handler = new(EmptyPage);

    await CreateClient(handler).SearchAsync(string.Empty, SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal("http://api.test/api/search?q=&offset=0&limit=50", Assert.Single(handler.Requests).Uri.AbsoluteUri);
  }

  [Fact]
  public async Task SearchAsync_Answer_ParsesThePageIncludingANullDocumentNumber()
  {
    const string body = """
      {"total":2,"offset":0,"limit":50,"hits":[
        {"sheetId":"11111111-1111-1111-1111-111111111111","bundleId":"22222222-2222-2222-2222-222222222222","pageNumber":1,"documentNumber":10423},
        {"sheetId":"33333333-3333-3333-3333-333333333333","bundleId":"22222222-2222-2222-2222-222222222222","pageNumber":2,"documentNumber":null}
      ]}
      """;

    SearchPage page = await CreateClient(new RecordingHttpMessageHandler(body)).SearchAsync("", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal(2, page.Total);
    Assert.Equal(0, page.Offset);
    Assert.Equal(50, page.Limit);
    Assert.Collection(
      page.Hits,
      h => Assert.Equal(new SearchHit(Guid.Parse("11111111-1111-1111-1111-111111111111"), Guid.Parse("22222222-2222-2222-2222-222222222222"), 1, 10423), h),
      h => Assert.Equal(new SearchHit(Guid.Parse("33333333-3333-3333-3333-333333333333"), Guid.Parse("22222222-2222-2222-2222-222222222222"), 2, null), h));
  }

  [Fact]
  public async Task SearchAsync_Filters_BecomeEscapedQueryParametersAfterThePage()
  {
    RecordingHttpMessageHandler handler = new(EmptyPage);
    SearchFilters filters = new()
    {
      DocumentNumbers = [10423, 7],
      ContentTypes = ["application/pdf"],
      FileName = "invoice 2024",
      AuthorNames = ["Doe & Co", "Ann"],
      CreatedFrom = new DateOnly(2026, 1, 1),
      CreatedTo = new DateOnly(2026, 1, 31),
      UploadedFrom = new DateOnly(2026, 12, 1),
      UploadedTo = new DateOnly(2026, 12, 20),
      UploadedBy = ["alice"],
      FileMeta = [new("dept", "a=b&c")],
    };

    await CreateClient(handler).SearchAsync("x", filters, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal(
      "http://api.test/api/search?q=x&offset=0&limit=50&documentNumber=10423&documentNumber=7&contentType=application%2Fpdf"
      + "&fileName=invoice%202024&authorName=Doe%20%26%20Co&authorName=Ann&createdFrom=2026-01-01&createdTo=2026-01-31&uploadedFrom=2026-12-01&uploadedTo=2026-12-20"
      + "&uploadedBy=alice&fileMeta=dept%3Da%3Db%26c",
      Assert.Single(handler.Requests).Uri.AbsoluteUri);
  }

  [Fact]
  public async Task GetSearchFacetsAsync_FiltersAndLimits_SentWithRepeatsAndTheLocalTz()
  {
    RecordingHttpMessageHandler handler = new(FacetsBody);
    FakeTimeProvider time = new(Start);
    time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"));
    SearchFilters filters = new() { UploadedBy = ["p-1", "p-2"], TagIds = [Guid.Parse("11111111-1111-1111-1111-111111111111")], RoutedToMe = true };

    await CreateClient(handler, time).GetSearchFacetsAsync("lease", filters, new FacetLimits(200, 10, 20), TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal(
      "http://api.test/api/search/facets?q=lease&tagLimit=200&uploaderLimit=10&authorLimit=20&assigneeLimit=10&uploadedBy=p-1&uploadedBy=p-2"
      + "&tag=11111111-1111-1111-1111-111111111111&routedToMe=true&tz=Europe%2FBerlin",
      uri.AbsoluteUri);
  }

  [Fact]
  public async Task GetSearchFacetsAsync_Answer_ReadsEveryFacet()
  {
    SearchFacets facets = await CreateClient(new RecordingHttpMessageHandler(FacetsBody)).GetSearchFacetsAsync(string.Empty, SearchFilters.None, new FacetLimits(10, 10, 10), TestContext.Current.CancellationToken);

    Assert.Equal([new FacetDocumentType(Guid.Parse("22222222-2222-2222-2222-222222222222"), 402), new FacetDocumentType(null, 3)], facets.DocumentTypes);
    Assert.Equal([new FacetFileType("application/pdf", 400)], facets.FileTypes);
    Assert.Equal([new FacetTag(Guid.Parse("11111111-1111-1111-1111-111111111111"), 12)], facets.Tags);
    Assert.Equal([new FacetUploader("p-me", "Robin Diaz", true, 5)], facets.UploadedBy);
    Assert.Equal(7, facets.RoutedToMe);
    Assert.Equal(("day", "Europe/Berlin"), (facets.Uploaded.Interval, facets.Uploaded.TimeZone));
    Assert.Equal([new FacetHistogramBucket(new DateOnly(2026, 12, 18), 34)], facets.Uploaded.Buckets);
    Assert.Equal(9, facets.TookMs);
    Assert.Equal([new FacetFileTypeGroup("pdf", 400)], facets.FileTypeGroups);
    Assert.Equal([new FacetAuthor("Alex Morgan", 12)], facets.Authors);
  }

  [Fact]
  public async Task GetSearchFacetsAsync_IncompleteAnswer_ThrowsScriniumApiException()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"documentTypes":[]}"""));

    await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetSearchFacetsAsync("x", SearchFilters.None, new FacetLimits(10, 10, 10), TestContext.Current.CancellationToken));
  }

  private const string FacetsBody = """
    {"documentTypes":[{"id":"22222222-2222-2222-2222-222222222222","count":402},{"id":null,"count":3}],
     "fileTypes":[{"contentType":"application/pdf","count":400}],
     "tags":[{"id":"11111111-1111-1111-1111-111111111111","count":12}],
     "uploadedBy":[{"principalId":"p-me","displayName":"Robin Diaz","isMe":true,"count":5}],
     "fileTypeGroups":[{"group":"pdf","count":400}],
     "authors":[{"name":"Alex Morgan","count":12}],
     "routedToMe":7,
     "uploaded":{"interval":"day","timeZone":"Europe/Berlin","buckets":[{"start":"2026-12-18","count":34}]},
     "tookMs":9}
    """;

  [Fact]
  public async Task FindInDocumentAsync_Always_AsksForOneHitWithAThousandPagesThatHaveEveryWordFilteredToTheDocument()
  {
    RecordingHttpMessageHandler handler = new(EmptyPage);

    await CreateClient(handler).FindInDocumentAsync("harbor \"main st\"", 10423, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal(
      "http://api.test/api/search?q=harbor%20%22main%20st%22&offset=0&limit=1&pages=1000&scope=page&documentNumber=10423",
      uri.AbsoluteUri);
  }

  [Fact]
  public async Task FindInDocumentAsync_Answer_ParsesTheMatchingPages()
  {
    const string body = """
      {"total":1,"offset":0,"limit":1,"tookMs":12,"hits":[
        {"sheetId":"55555555-5555-5555-5555-555555555555","bundleId":"55555555-5555-5555-5555-555555555555","pageNumber":1,"documentNumber":10423,
         "matchingPages":[{"sheetId":"55555555-5555-5555-5555-555555555555","pageNumber":1},{"sheetId":"66666666-6666-6666-6666-666666666666","pageNumber":2}],
         "matchingPageCount":2}]}
      """;

    SearchPage page = await CreateClient(new RecordingHttpMessageHandler(body)).FindInDocumentAsync("x", 10423, TestContext.Current.CancellationToken);

    SearchHit hit = Assert.Single(page.Hits);
    Assert.NotNull(hit.MatchingPages);
    Assert.Equal([1, 2], hit.MatchingPages.Select(p => p.PageNumber));
  }

  [Fact]
  public async Task FindInDocumentAsync_ServerFails_ThrowsScriniumApiException()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(statusCode: HttpStatusCode.InternalServerError));

    await Assert.ThrowsAsync<ScriniumApiException>(() => client.FindInDocumentAsync("x", 1, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task FindInDocumentAsync_NullQuery_ThrowsArgumentNullException()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(EmptyPage));

    await Assert.ThrowsAsync<ArgumentNullException>(() => client.FindInDocumentAsync(null!, 1, TestContext.Current.CancellationToken)); // null! tests the guard.
  }

  [Theory]
  [InlineData(SearchSort.UploadedNewest, "&sort=uploaded_desc")]
  [InlineData(SearchSort.UploadedOldest, "&sort=uploaded_asc")]
  [InlineData(SearchSort.DocumentNumberAscending, "&sort=doc_number_asc")]
  [InlineData(SearchSort.DocumentNumberDescending, "&sort=doc_number_desc")]
  [InlineData(SearchSort.TitleAscending, "&sort=title_asc")]
  [InlineData(SearchSort.TitleDescending, "&sort=title_desc")]
  [InlineData(SearchSort.AuthorAscending, "&sort=author_asc")]
  [InlineData(SearchSort.AuthorDescending, "&sort=author_desc")]
  [InlineData(SearchSort.PagesAscending, "&sort=pages_asc")]
  [InlineData(SearchSort.PagesDescending, "&sort=pages_desc")]
  [InlineData(SearchSort.FileTypeAscending, "&sort=file_type_asc")]
  [InlineData(SearchSort.FileTypeDescending, "&sort=file_type_desc")]
  [InlineData(SearchSort.Relevance, "")]
  public async Task SearchAsync_Sort_SendsItsParameterExceptForRelevance(SearchSort sort, string expected)
  {
    RecordingHttpMessageHandler handler = new(EmptyPage);

    await CreateClient(handler).SearchAsync("x", SearchFilters.None, sort, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal("http://api.test/api/search?q=x&offset=0&limit=50" + expected, Assert.Single(handler.Requests).Uri.AbsoluteUri);
  }

  [Fact]
  public void SortParameter_UnknownSort_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => ScriniumApiClient.SortParameter((SearchSort)99));
  }

  [Fact]
  public async Task SearchAsync_NullFilters_ThrowsArgumentNullException()
  {
    await Assert.ThrowsAsync<ArgumentNullException>(
      () => CreateClient(new RecordingHttpMessageHandler(EmptyPage)).SearchAsync("x", null!, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken)); // null! tests the guard.
  }

  [Fact]
  public async Task SearchAsync_Answer_ParsesFileFactsAndSnippetParts()
  {
    const string body = """
      {"total":1,"offset":0,"limit":50,"hits":[
        {"sheetId":"11111111-1111-1111-1111-111111111111","bundleId":"22222222-2222-2222-2222-222222222222","pageNumber":3,"documentNumber":10423,
         "fileName":"Invoice_2024-03.pdf","contentType":"application/pdf","uploadedAt":"2026-12-19T10:00:00+00:00",
         "snippet":[{"text":"the ","match":false},{"text":"invoice","match":true}],"fileTitle":"March invoice","fileAuthor":"Alex Morgan"}
      ]}
      """;

    SearchPage page = await CreateClient(new RecordingHttpMessageHandler(body)).SearchAsync("invoice", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    SearchHit hit = Assert.Single(page.Hits);
    Assert.Equal("Invoice_2024-03.pdf", hit.FileName);
    Assert.Equal("application/pdf", hit.ContentType);
    Assert.Equal(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero), hit.UploadedAt);
    Assert.Equal("March invoice", hit.FileTitle);
    Assert.Equal("Alex Morgan", hit.FileAuthor);
    Assert.NotNull(hit.Snippet);
    Assert.Equal([new SnippetPart("the ", false), new SnippetPart("invoice", true)], hit.Snippet);
  }

  [Fact]
  public async Task SearchAsync_Answer_ParsesMatchingPagesTheirCountsAndTook()
  {
    const string body = """
      {"total":2,"offset":0,"limit":50,"tookMs":213,"hits":[
        {"sheetId":"11111111-1111-1111-1111-111111111111","bundleId":"22222222-2222-2222-2222-222222222222","pageNumber":2,"documentNumber":7,
         "matchingPages":[{"sheetId":"11111111-1111-1111-1111-111111111111","pageNumber":2},{"sheetId":"33333333-3333-3333-3333-333333333333","pageNumber":5}],
         "matchingPageCount":9},
        {"sheetId":"44444444-4444-4444-4444-444444444444","bundleId":"55555555-5555-5555-5555-555555555555","pageNumber":1,"documentNumber":8,
         "matchingPages":null,"matchingPageCount":null}
      ]}
      """;

    SearchPage page = await CreateClient(new RecordingHttpMessageHandler(body)).SearchAsync("a", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal(213L, page.TookMs);
    Assert.Collection(
      page.Hits,
      hit =>
      {
        Assert.Equal(
          [new MatchingPage(Guid.Parse("11111111-1111-1111-1111-111111111111"), 2), new MatchingPage(Guid.Parse("33333333-3333-3333-3333-333333333333"), 5)],
          hit.MatchingPages);
        Assert.Equal(9, hit.MatchingPageCount);
      },
      hit =>
      {
        Assert.Null(hit.MatchingPages);
        Assert.Null(hit.MatchingPageCount);
      });
  }

  [Fact]
  public async Task SearchAsync_AnswerWithoutTook_ReadsZero()
  {
    SearchPage page = await CreateClient(new RecordingHttpMessageHandler(EmptyPage)).SearchAsync("a", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal(0L, page.TookMs);
    Assert.Null(page.IndexRoundTripMs);
    Assert.Null(page.ServerMs);
  }

  [Fact]
  public async Task SearchAsync_Timings_AreRead()
  {
    string body = """{"total":0,"offset":0,"limit":50,"hits":[],"tookMs":21,"indexRoundTripMs":38,"serverMs":61}""";

    SearchPage page = await CreateClient(new RecordingHttpMessageHandler(body)).SearchAsync("a", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal((21L, 38L, 61L), (page.TookMs, page.IndexRoundTripMs, page.ServerMs));
  }

  [Fact]
  public async Task SearchAsync_HitWithNullSnippet_ParsesAsNull()
  {
    const string body = """
      {"total":1,"offset":0,"limit":50,"hits":[
        {"sheetId":"11111111-1111-1111-1111-111111111111","bundleId":"11111111-1111-1111-1111-111111111111","pageNumber":1,"documentNumber":1,
         "fileName":"a.pdf","contentType":"application/pdf","uploadedAt":null,"snippet":null}
      ]}
      """;

    SearchPage page = await CreateClient(new RecordingHttpMessageHandler(body)).SearchAsync("a", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    SearchHit hit = Assert.Single(page.Hits);
    Assert.Null(hit.Snippet);
    Assert.Null(hit.UploadedAt);
  }

  [Theory]
  [InlineData("not json")]
  [InlineData("null")]
  [InlineData("{\"total\":1}")]
  public async Task SearchAsync_UnreadableAnswer_ThrowsScriniumApiException(string body)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(body));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.SearchAsync("", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken));

    Assert.Equal("The API's answer could not be read.", ex.Message);
  }

  [Fact]
  public async Task UploadAsync_File_PostsAMultipartFilePartWithNameAndContentType()
  {
    RecordingHttpMessageHandler handler = new(AcceptedJson);
    using (MemoryStream content = new("%PDF-1.4 synthetic"u8.ToArray()))
    {
      await CreateClient(handler).UploadAsync(content, "Invoice.pdf", "application/pdf", UploadChoice.None, TestContext.Current.CancellationToken);
    }

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Post, method);
    Assert.Equal("http://api.test/api/documents/upload", uri.AbsoluteUri);
    RecordedPart part = Assert.Single(Assert.Single(handler.MultipartRequests));
    Assert.Equal("form-data", part.Headers.ContentDisposition?.DispositionType);
    Assert.Equal("file", part.Headers.ContentDisposition?.Name);
    Assert.Equal("Invoice.pdf", part.Headers.ContentDisposition?.FileName);
    Assert.Equal("application/pdf", part.Headers.ContentType?.MediaType);
    Assert.Equal("%PDF-1.4 synthetic", part.Body);
  }

  [Fact]
  public async Task UploadAsync_WithTypeAndTags_AddsAFormFieldForTheTypeAndEachTag()
  {
    Guid typeId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000b1");
    Guid finance = Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1");
    Guid urgent = Guid.Parse("0198a3b4-0000-7000-8000-0000000000a2");
    RecordingHttpMessageHandler handler = new(AcceptedJson);
    using (MemoryStream content = new("%PDF-1.4 synthetic"u8.ToArray()))
    {
      await CreateClient(handler).UploadAsync(content, "Invoice.pdf", "application/pdf", new UploadChoice(typeId, [finance, urgent]), TestContext.Current.CancellationToken);
    }

    IReadOnlyList<RecordedPart> parts = Assert.Single(handler.MultipartRequests);
    Assert.Equal(["file", "documentTypeId", "tag", "tag"], parts.Select(p => p.Headers.ContentDisposition?.Name?.Trim('"')));
    Assert.Equal([typeId.ToString(), finance.ToString(), urgent.ToString()], parts.Skip(1).Select(p => p.Body));
  }

  [Fact]
  public async Task UploadAsync_AcceptedAnswer_ReturnsTheJobBundleAndDocumentNumber()
  {
    using (MemoryStream content = new([1, 2, 3]))
    {
      RecordingHttpMessageHandler handler = new(AcceptedJson, HttpStatusCode.Accepted);

      UploadAccepted accepted = await CreateClient(handler).UploadAsync(content, "a.png", "image/png", UploadChoice.None, TestContext.Current.CancellationToken);

      Assert.Equal(
        new UploadAccepted(Guid.Parse("33333333-3333-3333-3333-333333333333"), Guid.Parse("44444444-4444-4444-4444-444444444444"), 10423),
        accepted);
    }
  }

  [Theory]
  [InlineData("{}")]
  [InlineData("""{"bundleId":"44444444-4444-4444-4444-444444444444","documentNumber":1}""")]
  [InlineData("""{"jobId":"33333333-3333-3333-3333-333333333333","documentNumber":1}""")]
  [InlineData("""{"jobId":"33333333-3333-3333-3333-333333333333","bundleId":"44444444-4444-4444-4444-444444444444"}""")]
  [InlineData("""{"jobId":"not-a-guid","bundleId":"44444444-4444-4444-4444-444444444444","documentNumber":1}""")]
  [InlineData("""{"jobId":"33333333-3333-3333-3333-333333333333","bundleId":{"value":"44444444-4444-4444-4444-444444444444"},"documentNumber":1}""")]
  [InlineData("""{"jobId":"33333333-3333-3333-3333-333333333333","bundleId":"44444444-4444-4444-4444-444444444444","documentNumber":0}""")]
  [InlineData("""{"jobId":"33333333-3333-3333-3333-333333333333","bundleId":"44444444-4444-4444-4444-444444444444","documentNumber":"7"}""")]
  [InlineData("[]")]
  [InlineData("not json")]
  public void ParseUploadAccepted_NoUsableAnswer_ReturnsNull(string body)
  {
    Assert.Null(ScriniumApiClient.ParseUploadAccepted(body));
  }

  private const string UploadJson = """
    {"jobId":"33333333-3333-3333-3333-333333333333","bundleId":"44444444-4444-4444-4444-444444444444","documentNumber":10452,
     "fileName":"scan.pdf","contentType":"application/pdf","sizeBytes":2048,"pageCount":3,"converted":false,
     "uploadedAt":"2026-12-22T14:06:02Z","uploadedBy":"you","state":"processing","stage":"OCR",
     "stages":[{"name":"Received","state":"done"},{"name":"OCR","state":"active"}],
     "progress":{"done":1,"total":3},"error":null,"indexed":false,"canRetry":false}
    """;

  [Theory]
  [InlineData(UploadListFilter.All, null, "http://api.test/api/uploads?filter=all&limit=50")]
  [InlineData(UploadListFilter.InProgress, null, "http://api.test/api/uploads?filter=in_progress&limit=50")]
  [InlineData(UploadListFilter.Failed, null, "http://api.test/api/uploads?filter=failed&limit=50")]
  [InlineData(UploadListFilter.Mine, "MTIz+/=", "http://api.test/api/uploads?filter=mine&limit=50&after=MTIz%2B%2F%3D")]
  public async Task ListUploadsAsync_FilterAndCursor_GetsTheUploadsPath(UploadListFilter filter, string? after, string expected)
  {
    RecordingHttpMessageHandler handler = new("""{"items":[],"nextCursor":null,"counts":{"all":0,"inProgress":0,"failed":0,"mine":0}}""");

    await CreateClient(handler).ListUploadsAsync(filter, after, 50, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Get, expected), (method, uri.AbsoluteUri));
  }

  [Fact]
  public async Task ListUploadsAsync_Answer_ParsesTheUploadsCursorAndCounts()
  {
    string body = JsonSerializer.Serialize(new { items = new[] { Json(UploadJson) }, nextCursor = "abc", counts = new { all = 214, inProgress = 7, failed = 2, mine = 41 } });

    UploadList list = await CreateClient(new RecordingHttpMessageHandler(body)).ListUploadsAsync(UploadListFilter.All, null, 50, TestContext.Current.CancellationToken);

    UploadEntry entry = Assert.Single(list.Items);
    Assert.Equal(("scan.pdf", "processing", "OCR", 10452L, new UploadProgress(1, 3)), (entry.FileName, entry.State, entry.Stage, entry.DocumentNumber!.Value, entry.Progress)); // ! : the JSON has it.
    Assert.Equal([new UploadStage("Received", "done"), new UploadStage("OCR", "active")], entry.Stages);
    Assert.Equal("abc", list.NextCursor);
    Assert.Equal(new UploadCounts(214, 7, 2, 41), list.Counts);
  }

  private const string AccessJson = """
    {"entries":[{"principalId":"a11ce000-0000-4000-8000-000000000001","kind":"user","displayName":"Ada","level":"manage","source":"upload_default","createdAt":"2026-12-22T09:00:00Z"}]}
    """;

  [Fact]
  public async Task GetBundleAccessAsync_Bundle_GetsItsAccessPathAndParsesTheEntries()
  {
    RecordingHttpMessageHandler handler = new(AccessJson);

    BundleAccess access = await CreateClient(handler).GetBundleAccessAsync(Guid.Parse("44444444-4444-4444-4444-444444444444"), TestContext.Current.CancellationToken);

    Assert.Equal("http://api.test/api/bundles/44444444-4444-4444-4444-444444444444/access", Assert.Single(handler.Requests).Uri.AbsoluteUri);
    BundleAccessEntry entry = Assert.Single(access.Entries);
    Assert.Equal(("Ada", BundleAccessEntry.UserKind, AccessLevels.Manage, BundleAccessEntry.UploadDefaultSource), (entry.DisplayName, entry.Kind, entry.Level, entry.Source));
  }

  [Fact]
  public async Task GetBundleAccessAsync_EntryWithoutLevel_ThrowsUnreadable()
  {
    RecordingHttpMessageHandler handler = new("""{"entries":[{"principalId":"a11ce000-0000-4000-8000-000000000001","kind":"user","displayName":"Ada","source":"person"}]}""");

    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetBundleAccessAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateBundleAccessAsync_Changes_PutsTheEntriesAndRemovalsAsJson()
  {
    RecordingHttpMessageHandler handler = new(AccessJson);
    Guid owner = Guid.Parse("a11ce000-0000-4000-8000-000000000001");
    Guid staff = Guid.Parse("57aff000-0000-4000-8000-000000000004");

    await CreateClient(handler).UpdateBundleAccessAsync(Guid.Parse("44444444-4444-4444-4444-444444444444"), [new AccessChange(owner, AccessLevels.Manage)], [staff], TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? sent) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Put, "http://api.test/api/bundles/44444444-4444-4444-4444-444444444444/access"), (method, uri.AbsoluteUri));
    using (JsonDocument body = JsonDocument.Parse(sent ?? "{}"))
    {
      JsonElement entry = Assert.Single(body.RootElement.GetProperty("entries").EnumerateArray());
      Assert.Equal((owner, "manage"), (entry.GetProperty("principalId").GetGuid(), entry.GetProperty("level").GetString()));
      Assert.Equal(staff, Assert.Single(body.RootElement.GetProperty("remove").EnumerateArray()).GetGuid());
    }
  }

  [Fact]
  public async Task UpdateBundleAccessAsync_Conflict_ThrowsWithTheServersMessage()
  {
    RecordingHttpMessageHandler handler = new("""{"title":"Conflict","status":409,"detail":"Someone must keep Manage on the document."}""", HttpStatusCode.Conflict);

    ScriniumApiException error = await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).UpdateBundleAccessAsync(Guid.NewGuid(), [], [], TestContext.Current.CancellationToken));

    Assert.Contains("Someone must keep Manage", error.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchPrincipalsAsync_Query_GetsThePickerPathAndParsesThePrincipals()
  {
    RecordingHttpMessageHandler handler = new("""[{"id":"57aff000-0000-4000-8000-000000000004","kind":"group","displayName":"Staff"}]""");

    IReadOnlyList<PrincipalSummary> found = await CreateClient(handler).SearchPrincipalsAsync("st af", 20, TestContext.Current.CancellationToken);

    Assert.Equal("http://api.test/api/principals?kinds=user%2Cgroup&limit=20&query=st%20af", Assert.Single(handler.Requests).Uri.AbsoluteUri);
    Assert.Equal(new PrincipalSummary(Guid.Parse("57aff000-0000-4000-8000-000000000004"), "group", "Staff"), Assert.Single(found));
  }

  [Fact]
  public async Task RegisterGroupAsync_GroupId_PostsItTrimmed()
  {
    RecordingHttpMessageHandler handler = new("""{"id":"57aff000-0000-4000-8000-000000000004","kind":"group","displayName":"night-shift"}""");

    PrincipalSummary group = await CreateClient(handler).RegisterGroupAsync(" night-shift ", TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? sent) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, "http://api.test/api/principals/groups"), (method, uri.AbsoluteUri));
    using (JsonDocument body = JsonDocument.Parse(sent ?? "{}"))
    {
      Assert.Equal("night-shift", body.RootElement.GetProperty("groupId").GetString());
    }

    Assert.Equal("night-shift", group.DisplayName);
  }

  [Fact]
  public async Task ListUploadsAsync_EntryTheCallerCannotRead_ParsesItWithTheFileNameHidden()
  {
    JsonObject hidden = JsonNode.Parse(UploadJson)?.AsObject() ?? throw new InvalidOperationException("Bad test JSON.");
    hidden["fileName"] = null;
    hidden["canRead"] = false;
    string body = JsonSerializer.Serialize(new { items = new[] { hidden }, nextCursor = (string?)null, counts = new { all = 1, inProgress = 1, failed = 0, mine = 0 } });

    UploadList list = await CreateClient(new RecordingHttpMessageHandler(body)).ListUploadsAsync(UploadListFilter.All, null, 50, TestContext.Current.CancellationToken);

    UploadEntry entry = Assert.Single(list.Items);
    Assert.Equal(((string?)null, false, UploadEntry.HiddenFileName), (entry.FileName, entry.CanRead, entry.DisplayFileName));
  }

  [Fact]
  public async Task ListUploadsAsync_ReadableEntryWithoutFileName_ThrowsUnreadable()
  {
    JsonObject broken = JsonNode.Parse(UploadJson)?.AsObject() ?? throw new InvalidOperationException("Bad test JSON.");
    broken["fileName"] = null;
    string body = JsonSerializer.Serialize(new { items = new[] { broken }, nextCursor = (string?)null, counts = new { all = 1, inProgress = 1, failed = 0, mine = 0 } });

    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(new RecordingHttpMessageHandler(body)).ListUploadsAsync(UploadListFilter.All, null, 50, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ListUploadsAsync_EntryWithoutStages_ThrowsUnreadable()
  {
    RecordingHttpMessageHandler handler = new("""{"items":[{"jobId":"33333333-3333-3333-3333-333333333333","fileName":"a.pdf"}],"counts":{"all":1,"inProgress":0,"failed":0,"mine":1}}""");

    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).ListUploadsAsync(UploadListFilter.All, null, 50, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ListUploadsAsync_LimitBelowOne_ThrowsArgumentOutOfRange()
  {
    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CreateClient(new RecordingHttpMessageHandler("{}")).ListUploadsAsync(UploadListFilter.All, null, 0, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetUploadAsync_JobId_GetsItsPathAndParsesTheEvents()
  {
    string body = JsonSerializer.Serialize(new { upload = Json(UploadJson), events = new[] { new { at = "2026-12-22T14:06:02Z", kind = "received", stage = "Received", detail = (string?)null } } });
    RecordingHttpMessageHandler handler = new(body);

    UploadDetails details = await CreateClient(handler).GetUploadAsync(Guid.Parse("33333333-3333-3333-3333-333333333333"), TestContext.Current.CancellationToken);

    Assert.Equal("http://api.test/api/uploads/33333333-3333-3333-3333-333333333333", Assert.Single(handler.Requests).Uri.AbsoluteUri);
    Assert.Equal("scan.pdf", details.Upload.FileName);
    UploadEvent received = Assert.Single(details.Events);
    Assert.Equal(UploadEvent.ReceivedKind, received.Kind);
  }

  [Fact]
  public async Task RetryUploadAsync_Accepted_PostsToTheRetryPathAndReturnsTheUpload()
  {
    RecordingHttpMessageHandler handler = new(UploadJson, HttpStatusCode.Accepted);

    UploadEntry entry = await CreateClient(handler).RetryUploadAsync(Guid.Parse("33333333-3333-3333-3333-333333333333"), TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, "http://api.test/api/uploads/33333333-3333-3333-3333-333333333333/retry"), (method, uri.AbsoluteUri));
    Assert.Equal("processing", entry.State);
  }

  [Fact]
  public async Task RetryUploadAsync_Conflict_ThrowsWithTheServersReason()
  {
    RecordingHttpMessageHandler handler = new("""{"detail":"The upload is not failed."}""", HttpStatusCode.Conflict);

    ScriniumApiException error = await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).RetryUploadAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));

    Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
    Assert.Contains("The upload is not failed.", error.Message, StringComparison.Ordinal);
  }

  private static JsonElement Json(string json)
  {
    using (JsonDocument document = JsonDocument.Parse(json))
    {
      return document.RootElement.Clone();
    }
  }

  [Fact]
  public void FilterParameter_UnknownFilter_ThrowsArgumentOutOfRange()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => ScriniumApiClient.FilterParameter((UploadListFilter)99));
  }

  [Fact]
  public async Task GetIndexStatusAsync_Answer_GetsTheStatusPathAndParsesIt()
  {
    RecordingHttpMessageHandler handler = new("""{"pendingChanges":12,"failedChanges":1,"oldestPendingAt":"2026-12-22T14:00:00Z","upToDate":false}""");

    IndexStatus status = await CreateClient(handler).GetIndexStatusAsync(TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Get, "http://api.test/api/status/index"), (method, uri.AbsoluteUri));
    Assert.Equal(new IndexStatus(12, 1, false), status);
  }

  [Fact]
  public async Task GetIndexStatusAsync_ServerError_ThrowsWithTheStatusCode()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("{}", HttpStatusCode.InternalServerError));

    ScriniumApiException error = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetIndexStatusAsync(TestContext.Current.CancellationToken));

    Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
  }

  [Fact]
  public async Task GetUploadStatusAsync_JobId_GetsItsStatusPath()
  {
    RecordingHttpMessageHandler handler = new("""{"jobId":"33333333-3333-3333-3333-333333333333","state":"Processing","error":null}""");

    await CreateClient(handler).GetUploadStatusAsync(Guid.Parse("33333333-3333-3333-3333-333333333333"), TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("http://api.test/api/documents/uploads/33333333-3333-3333-3333-333333333333", uri.AbsoluteUri);
  }

  [Theory]
  [InlineData("""{"state":"Processing","error":null}""", UploadProcessingState.Processing, null)]
  [InlineData("""{"state":"Ready"}""", UploadProcessingState.Ready, null)]
  [InlineData("""{"state":"Failed","error":"The file has no pages."}""", UploadProcessingState.Failed, "The file has no pages.")]
  [InlineData("""{"state":"Failed","error":"  "}""", UploadProcessingState.Failed, null)]
  public async Task GetUploadStatusAsync_Answer_ParsesTheStateAndError(string body, UploadProcessingState state, string? error)
  {
    UploadStatus status = await CreateClient(new RecordingHttpMessageHandler(body)).GetUploadStatusAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

    Assert.Equal(new UploadStatus(state, error), status);
  }

  [Fact]
  public async Task GetUploadStatusAsync_NotFound_ThrowsWithTheStatusCode()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"detail":"The upload was not found."}""", HttpStatusCode.NotFound));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetUploadStatusAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));

    Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
  }

  [Theory]
  [InlineData("{}")]
  [InlineData("""{"state":"Queued"}""")]
  [InlineData("""{"state":2}""")]
  [InlineData("not json")]
  public async Task GetUploadStatusAsync_UnreadableAnswer_ThrowsScriniumApiException(string body)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(body));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetUploadStatusAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));

    Assert.Equal("The API's answer could not be read.", ex.Message);
  }

  [Fact]
  public void ParseUploadStatus_LongError_IsCutTo300Characters()
  {
    string body = System.Text.Json.JsonSerializer.Serialize(new { state = "Failed", error = new string('x', 400) });

    UploadStatus? status = ScriniumApiClient.ParseUploadStatus(body);

    Assert.Equal(300, status?.Error?.Length);
  }

  [Fact]
  public async Task UploadAsync_AnswerWithoutJob_ThrowsScriniumApiException()
  {
    using (MemoryStream content = new([1]))
    {
      ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("{}"));

      ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.UploadAsync(content, "a.png", "image/png", UploadChoice.None, TestContext.Current.CancellationToken));

      Assert.Equal("The API's answer could not be read.", ex.Message);
    }
  }

  [Theory]
  [InlineData(HttpStatusCode.BadRequest, "File size exceeds the limit of 50MB.", "File size exceeds the limit of 50MB.")]
  [InlineData(HttpStatusCode.BadRequest, "\"The file is not a valid PDF.\"", "The file is not a valid PDF.")]
  [InlineData(HttpStatusCode.BadRequest, """{"title":"Bad Request","status":400,"detail":"Invalid BundleId format."}""", "Invalid BundleId format.")]
  [InlineData(HttpStatusCode.BadRequest, "", "The API answered with an error (400).")]
  [InlineData(HttpStatusCode.Unauthorized, "", "Sign in again: the API didn't accept your sign-in.")]
  [InlineData(HttpStatusCode.Forbidden, """{"detail":"An authenticated user with at least one access token is required."}""", "Your account has no access to Scrinium documents.")]
  [InlineData(HttpStatusCode.NotFound, "Bundle x does not exist.", "Not found.")]
  [InlineData(HttpStatusCode.InternalServerError, "boom", "The API answered with an error (500).")]
  [InlineData(HttpStatusCode.ServiceUnavailable, "", "The API answered with an error (503).")]
  public async Task UploadAsync_ErrorStatus_ThrowsWithTheSentenceAndStatusCode(HttpStatusCode statusCode, string body, string expected)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(body, statusCode));
    using (MemoryStream content = new([1]))
    {
      ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.UploadAsync(content, "a.png", "image/png", UploadChoice.None, TestContext.Current.CancellationToken));

      Assert.Equal(expected, ex.Message);
      Assert.Equal(statusCode, ex.StatusCode);
    }
  }

  [Theory]
  [InlineData(HttpStatusCode.BadRequest, "\"offset must be a whole number from 0 to 10000.\"", "offset must be a whole number from 0 to 10000.")]
  [InlineData(HttpStatusCode.Unauthorized, "", "Sign in again: the API didn't accept your sign-in.")]
  [InlineData(HttpStatusCode.Forbidden, "", "Your account has no access to Scrinium documents.")]
  [InlineData(HttpStatusCode.NotFound, "", "Not found.")]
  [InlineData(HttpStatusCode.InternalServerError, "", "The API answered with an error (500).")]
  public async Task SearchAsync_ErrorStatus_ThrowsWithTheSentenceAndStatusCode(HttpStatusCode statusCode, string body, string expected)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(body, statusCode));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.SearchAsync("", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken));

    Assert.Equal(expected, ex.Message);
    Assert.Equal(statusCode, ex.StatusCode);
  }

  [Fact]
  public void DescribeError_LongServerText_IsCutTo300Characters()
  {
    string message = ScriniumApiClient.DescribeError(HttpStatusCode.BadRequest, "  " + new string('x', 400) + "  ");

    Assert.Equal(new string('x', 300), message);
  }

  [Fact]
  public async Task SearchAsync_ConnectionFails_ThrowsCannotBeReached()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new HttpRequestException("connection refused")));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.SearchAsync("", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken));

    Assert.Equal("The API cannot be reached.", ex.Message);
    Assert.Null(ex.StatusCode);
  }

  [Fact]
  public async Task SearchAsync_Timeout_ThrowsCannotBeReached()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("timed out")));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.SearchAsync("", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken));

    Assert.Equal("The API cannot be reached.", ex.Message);
  }

  [Fact]
  public async Task UploadAsync_ConnectionFails_ThrowsCannotBeReached()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new HttpRequestException("connection refused")));
    using (MemoryStream content = new([1]))
    {
      ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.UploadAsync(content, "a.png", "image/png", UploadChoice.None, TestContext.Current.CancellationToken));

      Assert.Equal("The API cannot be reached.", ex.Message);
    }
  }

  [Fact]
  public async Task UploadAsync_Timeout_ThrowsCannotBeReached()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("timed out")));
    using (MemoryStream content = new([1]))
    {
      ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.UploadAsync(content, "a.png", "image/png", UploadChoice.None, TestContext.Current.CancellationToken));

      Assert.Equal("The API cannot be reached.", ex.Message);
    }
  }

  [Fact]
  public async Task SearchAsync_CallerCancels_ThrowsOperationCanceledException()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("cancelled")));
    using (CancellationTokenSource cts = new())
    {
      await cts.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SearchAsync("", SearchFilters.None, SearchSort.Relevance, 0, 50, cts.Token));
    }
  }

  [Fact]
  public async Task UploadAsync_CallerCancels_ThrowsOperationCanceledException()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("cancelled")));
    using (CancellationTokenSource cts = new())
    using (MemoryStream content = new([1]))
    {
      await cts.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.UploadAsync(content, "a.png", "image/png", UploadChoice.None, cts.Token));
    }
  }

  [Fact]
  public async Task GetBundleSheetsAsync_Id_GetsItsSheetsPath()
  {
    RecordingHttpMessageHandler handler = new(BundleJson);

    await CreateClient(handler).GetBundleSheetsAsync(BundleGuid, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("http://api.test/api/bundles/55555555-5555-5555-5555-555555555555/sheets", uri.ToString());
  }

  [Fact]
  public async Task GetBundleSheetsAsync_Answer_ParsesDocumentNumberAndSheetsInOrder()
  {
    BundleSheets bundle = await CreateClient(new RecordingHttpMessageHandler(BundleJson))
      .GetBundleSheetsAsync(BundleGuid, TestContext.Current.CancellationToken);

    Assert.Equal(BundleGuid, bundle.BundleId);
    Assert.Equal(10423, bundle.DocumentNumber);
    Assert.Collection(
      bundle.Sheets,
      sheet => Assert.Equal(new BundleSheet(BundleGuid, 1), sheet),
      sheet => Assert.Equal(new BundleSheet(Guid.Parse("66666666-6666-6666-6666-666666666666"), 2), sheet));
  }

  [Theory]
  [InlineData("not json")]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555","documentNumber":1}""")]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555","name":"a.pdf","sheets":[]}""")]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555","documentNumber":0,"sheets":[]}""")]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555","sheets":[]}""")]
  public async Task GetBundleSheetsAsync_UnreadableAnswer_ThrowsScriniumApiException(string body)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(body));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetBundleSheetsAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("The API's answer could not be read.", ex.Message);
  }

  [Theory]
  [InlineData(HttpStatusCode.Unauthorized, "Sign in again: the API didn't accept your sign-in.")]
  [InlineData(HttpStatusCode.Forbidden, "Your account has no access to Scrinium documents.")]
  [InlineData(HttpStatusCode.NotFound, "Not found.")]
  [InlineData(HttpStatusCode.InternalServerError, "The API answered with an error (500).")]
  public async Task GetBundleSheetsAsync_ErrorStatus_ThrowsWithTheSentenceAndStatusCode(HttpStatusCode statusCode, string expected)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"detail":"The bundle was not found."}""", statusCode));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetBundleSheetsAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal(expected, ex.Message);
    Assert.Equal(statusCode, ex.StatusCode);
  }

  [Fact]
  public async Task GetBundleSheetsAsync_ConnectionFails_ThrowsCannotBeReached()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new HttpRequestException("connection refused")));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetBundleSheetsAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("The API cannot be reached.", ex.Message);
    Assert.Null(ex.StatusCode);
  }

  [Fact]
  public async Task GetPagePdfAsync_Found_ReturnsTheBytesFromThePageRenditionPath()
  {
    byte[] pdf = [0x25, 0x50, 0x44, 0x46, 1, 2, 3];
    ByteResponseHandler handler = ByteResponseHandler.WithBytes(pdf);

    byte[] result = await CreateClient(handler).GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken);

    Assert.Equal(pdf, result);
    Assert.Equal("http://api.test/api/sheets/55555555-5555-5555-5555-555555555555/renditions/page", Assert.Single(handler.RequestUris).ToString());
  }

  [Fact]
  public async Task GetPagePdfAsync_EmptyBody_ReturnsNoBytes()
  {
    byte[] result = await CreateClient(ByteResponseHandler.WithBytes([])).GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken);

    Assert.Empty(result);
  }

  [Fact]
  public async Task GetPagePdfAsync_NotFound_ThrowsPageNotAvailable()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"detail":"The rendition is not available."}""", HttpStatusCode.NotFound));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("This page isn't available.", ex.Message);
    Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
  }

  [Theory]
  [InlineData(HttpStatusCode.Unauthorized, "Sign in again: the API didn't accept your sign-in.")]
  [InlineData(HttpStatusCode.InternalServerError, "The API answered with an error (500).")]
  public async Task GetPagePdfAsync_ErrorStatus_ThrowsWithTheSentence(HttpStatusCode statusCode, string expected)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("{}", statusCode));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal(expected, ex.Message);
  }

  [Fact]
  public async Task GetPagePdfAsync_ContentLengthOverLimit_ThrowsTooLargeWithoutReading()
  {
    ByteResponseHandler handler = new(() =>
    {
      StreamContent content = new(new ZeroStream(0));
      content.Headers.ContentLength = ScriniumApiClient.MaxPagePdfBytes + 1;
      return content;
    });

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("This page is too large to show (over 50 MB).", ex.Message);
  }

  [Fact]
  public async Task GetPagePdfAsync_BodyOverLimitWithoutContentLength_ThrowsTooLarge()
  {
    ByteResponseHandler handler = new(() => new StreamContent(new ZeroStream(ScriniumApiClient.MaxPagePdfBytes + 1)));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("This page is too large to show (over 50 MB).", ex.Message);
  }

  [Fact]
  public async Task GetPagePdfAsync_BodyExactlyAtLimit_ReturnsIt()
  {
    ByteResponseHandler handler = new(() => new StreamContent(new ZeroStream(ScriniumApiClient.MaxPagePdfBytes)));

    byte[] result = await CreateClient(handler).GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken);

    Assert.Equal(ScriniumApiClient.MaxPagePdfBytes, result.LongLength);
  }

  [Fact]
  public async Task GetPagePdfAsync_ConnectionFails_ThrowsCannotBeReached()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new HttpRequestException("connection refused")));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("The API cannot be reached.", ex.Message);
  }

  [Fact]
  public async Task GetPagePdfAsync_CallerCancels_ThrowsOperationCanceledException()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("cancelled")));
    using (CancellationTokenSource cancelled = new())
    {
      await cancelled.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetPagePdfAsync(BundleGuid, cancelled.Token));
    }
  }

  [Fact]
  public async Task GetThumbnailAsync_Found_ReturnsTheBytesFromTheThumbnailRenditionPath()
  {
    byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
    ByteResponseHandler handler = ByteResponseHandler.WithBytes(png);

    byte[] result = await CreateClient(handler).GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken);

    Assert.Equal(png, result);
    Assert.Equal("http://api.test/api/sheets/55555555-5555-5555-5555-555555555555/renditions/thumbnail", Assert.Single(handler.RequestUris).ToString());
  }

  [Fact]
  public async Task GetThumbnailAsync_NotFound_ThrowsThumbnailNotAvailable()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"detail":"The rendition is not available."}""", HttpStatusCode.NotFound));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("This thumbnail isn't available.", ex.Message);
    Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
  }

  [Theory]
  [InlineData(HttpStatusCode.Unauthorized, "Sign in again: the API didn't accept your sign-in.")]
  [InlineData(HttpStatusCode.Forbidden, "Your account has no access to Scrinium documents.")]
  [InlineData(HttpStatusCode.InternalServerError, "The API answered with an error (500).")]
  public async Task GetThumbnailAsync_ErrorStatus_ThrowsWithTheSentence(HttpStatusCode statusCode, string expected)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("{}", statusCode));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal(expected, ex.Message);
  }

  [Fact]
  public async Task GetThumbnailAsync_ContentLengthOverLimit_ThrowsTooLargeWithoutReading()
  {
    ByteResponseHandler handler = new(() =>
    {
      StreamContent content = new(new ZeroStream(0));
      content.Headers.ContentLength = ScriniumApiClient.MaxThumbnailBytes + 1;
      return content;
    });

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("This thumbnail is too large to show (over 2 MB).", ex.Message);
  }

  [Fact]
  public async Task GetThumbnailAsync_BodyOverLimitWithoutContentLength_ThrowsTooLarge()
  {
    ByteResponseHandler handler = new(() => new StreamContent(new ZeroStream(ScriniumApiClient.MaxThumbnailBytes + 1)));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("This thumbnail is too large to show (over 2 MB).", ex.Message);
  }

  [Fact]
  public async Task GetThumbnailAsync_BodyExactlyAtLimit_ReturnsIt()
  {
    ByteResponseHandler handler = new(() => new StreamContent(new ZeroStream(ScriniumApiClient.MaxThumbnailBytes)));

    byte[] result = await CreateClient(handler).GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken);

    Assert.Equal(ScriniumApiClient.MaxThumbnailBytes, result.LongLength);
  }

  [Fact]
  public async Task GetThumbnailAsync_ConnectionFails_ThrowsCannotBeReached()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new HttpRequestException("connection refused")));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("The API cannot be reached.", ex.Message);
  }

  [Fact]
  public async Task GetThumbnailAsync_CallerCancels_ThrowsOperationCanceledException()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("cancelled")));
    using (CancellationTokenSource cancelled = new())
    {
      await cancelled.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetThumbnailAsync(BundleGuid, cancelled.Token));
    }
  }

  [Fact]
  public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new ScriniumApiClient(new HttpClient(), null!)); // null! tests the guard.
  }

  [Fact]
  public async Task GetThumbnailAsync_BeingRendered_WaitsRetryAfterAndAsksAgainUntilItIsThere()
  {
    CountingTimeProvider time = new(Start);
    RenderingResponseHandler handler = new(time, renderingAnswers: 2, new RetryConditionHeaderValue(TimeSpan.FromSeconds(2)), [1, 2, 3]);

    Task<byte[]> thumbnail = CreateClient(handler, time).GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken);
    await AdvanceAfterEachWaitAsync(time, thumbnail, TimeSpan.FromSeconds(2));
    byte[] result = await thumbnail;

    Assert.Equal([1, 2, 3], result);
    Assert.Equal([Start, Start.AddSeconds(2), Start.AddSeconds(4)], handler.RequestTimes);
  }

  [Fact]
  public async Task GetPagePdfAsync_RetryAfterAsADate_WaitsUntilThatTime()
  {
    CountingTimeProvider time = new(Start);
    RenderingResponseHandler handler = new(time, renderingAnswers: 1, new RetryConditionHeaderValue(Start.AddSeconds(3)), [7]);

    Task<byte[]> page = CreateClient(handler, time).GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken);
    await AdvanceAfterEachWaitAsync(time, page, TimeSpan.FromSeconds(3));

    Assert.Equal([7], await page);
    Assert.Equal([Start, Start.AddSeconds(3)], handler.RequestTimes);
  }

  [Fact]
  public async Task GetThumbnailAsync_RetryAfterZero_WaitsTheShortestWaitBeforeAskingAgain()
  {
    CountingTimeProvider time = new(Start);
    RenderingResponseHandler handler = new(time, renderingAnswers: 1, new RetryConditionHeaderValue(TimeSpan.Zero), [7]);

    Task<byte[]> thumbnail = CreateClient(handler, time).GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken);
    await AdvanceAfterEachWaitAsync(time, thumbnail, ScriniumApiClient.MinRenderingWait);

    Assert.Equal([7], await thumbnail);
    Assert.Equal([Start, Start + ScriniumApiClient.MinRenderingWait], handler.RequestTimes);
  }

  [Fact]
  public async Task GetThumbnailAsync_StillBeingRenderedAfterTheLimit_ThrowsNotAvailableWithoutWaitingPastIt()
  {
    CountingTimeProvider time = new(Start);
    RenderingResponseHandler handler = new(time, renderingAnswers: int.MaxValue, new RetryConditionHeaderValue(TimeSpan.FromSeconds(2)), [7]);

    Task<byte[]> thumbnail = CreateClient(handler, time).GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken);
    await AdvanceAfterEachWaitAsync(time, thumbnail, TimeSpan.FromSeconds(2));
    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => thumbnail);

    // Asked at 0, 2, ..., 14 s; another wait would end at 16 s, past the 15 s limit.
    Assert.Equal(ScriniumApiClient.ThumbnailNotAvailableMessage, ex.Message);
    Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
    Assert.Equal(8, handler.RequestTimes.Count);
    Assert.Equal(Start.AddSeconds(14), handler.RequestTimes[^1]);
  }

  [Fact]
  public async Task GetPagePdfAsync_RetryAfterLongerThanTheLimit_ThrowsNotAvailableAtOnce()
  {
    CountingTimeProvider time = new(Start);
    RenderingResponseHandler handler = new(time, renderingAnswers: 1, new RetryConditionHeaderValue(TimeSpan.FromSeconds(30)), [7]);

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(
      () => CreateClient(handler, time).GetPagePdfAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal(ScriniumApiClient.PageNotAvailableMessage, ex.Message);
    Assert.Single(handler.RequestTimes);
    Assert.Equal(0, time.TimersCreated);
  }

  [Fact]
  public async Task GetThumbnailAsync_503WithoutRetryAfter_ThrowsTheErrorSentenceWithoutAskingAgain()
  {
    CountingTimeProvider time = new(Start);
    RenderingResponseHandler handler = new(time, renderingAnswers: 1, retryAfter: null, [7]);

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(
      () => CreateClient(handler, time).GetThumbnailAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("The API answered with an error (503).", ex.Message);
    Assert.Single(handler.RequestTimes);
  }

  [Fact]
  public async Task GetThumbnailAsync_CancelledWhileWaiting_StopsWaitingAndThrowsOperationCanceledException()
  {
    CountingTimeProvider time = new(Start);
    RenderingResponseHandler handler = new(time, renderingAnswers: int.MaxValue, new RetryConditionHeaderValue(TimeSpan.FromSeconds(2)), [7]);
    using (CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
    {
      Task<byte[]> thumbnail = CreateClient(handler, time).GetThumbnailAsync(BundleGuid, cancel.Token);
      await WaitUntilAsync(() => time.TimersCreated == 1);

      await cancel.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => thumbnail);
      Assert.Single(handler.RequestTimes);
    }
  }

  // Advances the clock by one wait each time the client starts a delay, until the call finishes.
  private static async Task AdvanceAfterEachWaitAsync(CountingTimeProvider time, Task call, TimeSpan wait)
  {
    int advanced = 0;
    while (true)
    {
      await WaitUntilAsync(() => call.IsCompleted || time.TimersCreated > advanced);
      if (call.IsCompleted)
      {
        return;
      }

      time.Advance(wait);
      advanced++;
    }
  }

  // The client's continuations run on the thread pool; wait for them without a real clock.
  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int i = 0; i < 100_000 && !condition(); i++)
    {
      await Task.Yield();
    }

    Assert.True(condition(), "The condition did not become true.");
  }

  private static ScriniumApiClient CreateClient(HttpMessageHandler handler, TimeProvider? time = null) =>
    new(new HttpClient(handler) { BaseAddress = Api }, time ?? new FakeTimeProvider(Start));
}