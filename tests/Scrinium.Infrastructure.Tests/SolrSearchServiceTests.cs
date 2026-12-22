using System.Net;
using System.Text.Json;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrSearchServiceTests
{
  private const string EmptyResponse = """{"response":{"numFound":0,"docs":[]}}""";
  private const string AccessFilter = "{!join from=bundle_id to=bundle_id}allowed_access_tokens:(\"user_1\")";
  private const string CollapseFilter = "{!collapse tag=bundle field=bundle_id sort='score desc,position asc'}";

  private static readonly Uri SolrCore = new("http://solr.test/solr/scrinium/");
  private static readonly string[] Tokens = ["user_1"];
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public async Task SearchSheetsAsync_SolrResponse_ReadsNumberFileNameContentTypeUploadTimeAndSnippet()
  {
    Guid id = Guid.NewGuid();
    Guid bundle = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$$"""
      {"response":{"numFound":7,"docs":[{"id":"{{{{bundle}}}}!{{{{id}}}}","sheet_id":["{{{{id}}}}"],"bundle_id":["{{{{bundle}}}}"],"position":[2048],"doc_number":[10423],
        "file_name":"Invoice_2024-03.pdf","content_type":"application/pdf","uploaded_at":"2026-12-19T10:00:00Z"}]},
       "highlighting":{"{{{{bundle}}}}!{{{{id}}}}":{"page_text":["the \uE000invoice\uE001 total"]}}}
      """);
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync(Request("invoice"), Tokens, TestContext.Current.CancellationToken);

    Assert.Equal(7, result.Total);
    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Equal(new Identity(id), hit.SheetId);
    Assert.Equal(new Identity(bundle), hit.BundleId);
    Assert.Equal(2048, hit.Position);
    Assert.Equal(10423, hit.DocumentNumber);
    Assert.Equal("Invoice_2024-03.pdf", hit.FileName);
    Assert.Equal("application/pdf", hit.ContentType);
    Assert.Equal(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero), hit.UploadedAt);
    Assert.NotNull(hit.Snippet);
    Assert.Equal([new("the ", false), new("invoice", true), new(" total", false)], hit.Snippet);
  }

  [Fact]
  public async Task SearchSheetsAsync_MatchOutsidePageText_HasNoSnippet()
  {
    Guid id = Guid.NewGuid();
    Guid bundle = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$$"""
      {"response":{"numFound":1,"docs":[{"id":"{{{{bundle}}}}!{{{{id}}}}","sheet_id":"{{{{id}}}}","bundle_id":"{{{{bundle}}}}","position":1024}]},"highlighting":{"{{{{bundle}}}}!{{{{id}}}}":{"page_text":[]}}}
      """);
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync(Request("smoke"), Tokens, TestContext.Current.CancellationToken);

    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Null(hit.Snippet);
    Assert.Null(hit.FileName);
    Assert.Null(hit.UploadedAt);
  }

  [Fact]
  public async Task SearchSheetsAsync_LaterPageHit_ReadsItsOwnNumberWithoutASecondRequest()
  {
    Guid bundle = Guid.NewGuid();
    Guid sheet = Guid.NewGuid();
    RecordingHttpMessageHandler handler = new($$$"""{"response":{"numFound":1,"docs":[{"id":"{{{bundle}}}!{{{sheet}}}","sheet_id":"{{{sheet}}}","bundle_id":"{{{bundle}}}","position":3072,"doc_number":77}]}}""");
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync(Request(string.Empty), Tokens, TestContext.Current.CancellationToken);

    SheetSearchHit hit = Assert.Single(result.Hits);
    Assert.Equal(new Identity(sheet), hit.SheetId);
    Assert.Equal(new Identity(bundle), hit.BundleId);
    Assert.Equal(77, hit.DocumentNumber);
    Assert.Single(handler.Requests);
  }

  [Fact]
  public async Task SearchSheetsAsync_Query_SendsTheTextAsTypedToEdismaxOverTheSevenFields()
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync(Request("acme (invoice OR receipt) -draft a:b"), ["user_1", "role_admin"], TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("/solr/scrinium/select", uri.AbsolutePath);
    Assert.Contains("q=acme (invoice OR receipt) -draft a:b&", Query(uri), StringComparison.Ordinal);
    Assert.Contains(
      "&defType=edismax&qf=page_text file_name file_title file_author file_subject file_keywords file_meta_text"
      + "&uf=-*&q.op=AND&lowercaseOperators=false&tie=0.1&",
      Query(uri),
      StringComparison.Ordinal);
    Assert.Contains("fq=doc_type:sheet&", Query(uri), StringComparison.Ordinal);
    Assert.Contains("fq={!join from=bundle_id to=bundle_id}allowed_access_tokens:(\"user_1\" OR \"role_admin\")&", Query(uri), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("10423")]
  [InlineData(" 7 ")]
  public async Task SearchSheetsAsync_WholeNumberQuery_AlsoSearchesTheDocumentNumber(string query)
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync(Request(query), Tokens, TestContext.Current.CancellationToken);

    Assert.Contains(" file_meta_text doc_number&", Query(handler.Requests[0].Uri), StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_Always_CollapsesToOneHitPerBundleWithTaggedCollapseAndBundleSort()
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync(new SheetSearchRequest("invoice", 40, 10, SheetSearchFilters.None), Tokens, TestContext.Current.CancellationToken);

    string query = Query(handler.Requests[0].Uri);
    Assert.Contains("&fq=" + CollapseFilter + "&", query, StringComparison.Ordinal);
    Assert.Contains("&start=40&", query, StringComparison.Ordinal);
    Assert.Contains("&rows=10&", query, StringComparison.Ordinal);
    Assert.Contains("&sort=score desc,bundle_id asc&", query, StringComparison.Ordinal);
    Assert.Contains("&fl=id,sheet_id,bundle_id,position,doc_number,file_name,content_type,uploaded_at", query, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_NonBlankQuery_SendsUnifiedHighlightParametersWithPrivateUseMarkers()
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync(Request("invoice"), Tokens, TestContext.Current.CancellationToken);

    Uri uri = handler.Requests[0].Uri;
    Assert.EndsWith(
      "&hl=true&hl.method=unified&hl.fl=page_text&hl.snippets=1&hl.fragsize=160&hl.tag.pre=%EE%80%80&hl.tag.post=%EE%80%81",
      uri.AbsoluteUri,
      StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("")]
  [InlineData("   ")]
  public async Task SearchSheetsAsync_BlankQuery_MatchesAllWithoutHighlighting(string blank)
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync(Request(blank), Tokens, TestContext.Current.CancellationToken);

    string query = Query(handler.Requests[0].Uri);
    Assert.Contains("q=*:*&", query, StringComparison.Ordinal);
    Assert.DoesNotContain("hl", query, StringComparison.Ordinal);
    Assert.DoesNotContain("defType", query, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchSheetsAsync_NoFilters_SendsOnlyTypeAccessAndCollapseFilters()
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);
    SolrSearchService service = CreateService(handler);

    await service.SearchSheetsAsync(Request("x"), Tokens, TestContext.Current.CancellationToken);

    Assert.Equal(["doc_type:sheet", AccessFilter, CollapseFilter], FilterQueries(handler.Requests[0].Uri));
  }

  [Fact]
  public async Task SearchSheetsAsync_EveryFilter_BecomesOneTaggedFilterQuery()
  {
    RecordingHttpMessageHandler handler = new(EmptyResponse);
    SolrSearchService service = CreateService(handler);
    SheetSearchFilters filters = new()
    {
      DocumentNumbers = [10423, 7],
      ContentTypes = ["application/pdf", "image/png"],
      FileName = "invoice 2024",
      Author = "doe",
      CreatedFrom = new DateOnly(2024, 1, 1),
      CreatedTo = new DateOnly(2024, 1, 31),
      UploadedFrom = new DateOnly(2026, 12, 1),
      UploadedBy = ["alice"],
      FileMeta = [new("synthetic", "true"), new("dept", "a=b")],
    };

    await service.SearchSheetsAsync(new SheetSearchRequest("x", 0, 20, filters), Tokens, TestContext.Current.CancellationToken);

    Assert.Equal(
      [
        "doc_type:sheet",
        AccessFilter,
        "{!tag=documentNumber}doc_number:(10423 OR 7)",
        "{!tag=contentType}content_type:(\"application/pdf\" OR \"image/png\")",
        "{!tag=fileName}file_name:(invoice AND 2024)",
        "{!tag=author}file_author:(doe)",
        "{!tag=created}file_created:[2024-01-01T00:00:00Z TO 2024-01-31T00:00:00Z+1DAY}",
        "{!tag=uploaded}uploaded_at:[2026-12-01T00:00:00Z TO *]",
        "{!tag=uploadedBy}uploaded_by:(\"alice\")",
        "{!tag=fileMeta}file_meta:(\"synthetic=true\" OR \"dept=a=b\")",
        CollapseFilter,
      ],
      FilterQueries(handler.Requests[0].Uri));
  }

  [Fact]
  public async Task SearchSheetsAsync_NoTokens_ReturnsEmptyWithoutCallingSolr()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);

    SheetSearchResult result = await service.SearchSheetsAsync(Request("text"), [], TestContext.Current.CancellationToken);

    Assert.Equal(0, result.Total);
    Assert.Empty(result.Hits);
    Assert.Empty(handler.Requests);
  }

  [Theory]
  [InlineData(-1, 20)]
  [InlineData(0, 0)]
  [InlineData(0, -5)]
  public async Task SearchSheetsAsync_InvalidOffsetOrLimit_ThrowsArgumentOutOfRangeException(int offset, int limit)
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);

    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
      () => service.SearchSheetsAsync(new SheetSearchRequest("x", offset, limit, SheetSearchFilters.None), Tokens, TestContext.Current.CancellationToken));
    Assert.Empty(handler.Requests);
  }

  [Fact]
  public async Task SearchSheetsAsync_SolrError_ThrowsHttpRequestException()
  {
    SolrSearchService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.BadRequest));

    await Assert.ThrowsAsync<HttpRequestException>(() => service.SearchSheetsAsync(Request("x"), Tokens, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateAsync_UpsertsOnly_PostsOneArrayWithBundlesFirstAndCommitWithin()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 10423, UploadedAt, "alice");
    bundle.SetAllowedAccessTokens(["user_1"]);
    Sheet first = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 1024, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, "alice");
    SourceFile file = SourceFile.CreateOriginal(first.SourceFileId, "blob", "Invoice.pdf", "application/pdf", 1234, new string('a', 64), 2);
    Sheet second = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 2048, file.Id, 1, UploadedAt, "alice");

    await service.UpdateAsync(
      new SearchIndexBatch([new SheetIndexEntry(first, 10423, file, [new("author", "Doe")], bundle.AllowedAccessTokens), new SheetIndexEntry(second, 10423, file, [], bundle.AllowedAccessTokens)], [bundle], [], []),
      TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Post, method);
    Assert.Equal("http://solr.test/solr/scrinium/update?commitWithin=1000", uri.ToString());
    Assert.DoesNotContain("commit=true", uri.Query, StringComparison.Ordinal);
    using (JsonDocument json = JsonDocument.Parse(body!)) // Body is always set for POST.
    {
      Assert.Equal(3, json.RootElement.GetArrayLength());
      JsonElement bundleDoc = json.RootElement[0];
      Assert.Equal(bundle.Id.Value + "!bundle", bundleDoc.GetProperty("id").GetString());
      Assert.Equal("user_1", Assert.Single(bundleDoc.GetProperty("allowed_access_tokens").EnumerateArray()).GetString());
      JsonElement doc = json.RootElement[1];
      Assert.Equal(bundle.Id.Value + "!" + first.Id.Value, doc.GetProperty("id").GetString());
      Assert.Equal(10423, doc.GetProperty("doc_number").GetInt64());
      Assert.Equal("Doe", doc.GetProperty("file_author").GetString());
      Assert.False(doc.TryGetProperty("allowed_access_tokens", out _));
      Assert.Equal("user_1", Assert.Single(doc.GetProperty("access_tokens").EnumerateArray()).GetString());
      Assert.Equal(second.Id.Value.ToString(), json.RootElement[2].GetProperty("sheet_id").GetString());
    }
  }

  [Fact]
  public async Task UpdateAsync_DeletesOnly_PostsOneDeleteByIdsCommandWithBundleAndSheetIds()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Identity bundle = Identity.FromGuid(Guid.NewGuid());
    Identity oldBundle = Identity.FromGuid(Guid.NewGuid());
    Identity sheet = Identity.FromGuid(Guid.NewGuid());

    await service.UpdateAsync(new SearchIndexBatch([], [], [new SheetDocumentKey(oldBundle, sheet)], [bundle]), TestContext.Current.CancellationToken);

    (HttpMethod _, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal("http://solr.test/solr/scrinium/update?commitWithin=1000", uri.ToString());
    string expected = JsonSerializer.Serialize(new { delete = new[] { bundle.Value + "!bundle", oldBundle.Value + "!" + sheet.Value } });
    Assert.Equal(expected, body);
  }

  [Fact]
  public async Task UpdateAsync_UpsertsAndDeletes_PostsTwoRequests()
  {
    RecordingHttpMessageHandler handler = new();
    SolrSearchService service = CreateService(handler);
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, "alice");
    SourceFile file = SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "a.pdf", "application/pdf", 1, new string('a', 64), 1);

    // The sheet moved: its new document is written and the one under its old bundle deleted.
    await service.UpdateAsync(
      new SearchIndexBatch([new SheetIndexEntry(sheet, 1, file, [], [])], [], [new SheetDocumentKey(Identity.FromGuid(Guid.NewGuid()), sheet.Id)], []),
      TestContext.Current.CancellationToken);

    Assert.Equal(2, handler.Requests.Count);
    Assert.All(handler.Requests, r => Assert.Equal("http://solr.test/solr/scrinium/update?commitWithin=1000", r.Uri.ToString()));
    using (JsonDocument upserts = JsonDocument.Parse(handler.Requests[0].Body!)) // Body is always set for POST.
    using (JsonDocument deletes = JsonDocument.Parse(handler.Requests[1].Body!))
    {
      Assert.Equal(JsonValueKind.Array, upserts.RootElement.ValueKind);
      Assert.Equal(JsonValueKind.Array, deletes.RootElement.GetProperty("delete").ValueKind);
    }
  }

  [Fact]
  public async Task UpdateAsync_EmptyBatch_SendsNoRequest()
  {
    RecordingHttpMessageHandler handler = new();

    await CreateService(handler).UpdateAsync(SearchIndexBatch.Empty, TestContext.Current.CancellationToken);

    Assert.Empty(handler.Requests);
  }

  [Fact]
  public async Task UpdateAsync_DocumentIndexedAndDeleted_ThrowsArgumentExceptionWithoutARequest()
  {
    RecordingHttpMessageHandler handler = new();
    Sheet sheet = Sheet.Create(Identity.FromGuid(Guid.NewGuid()), Identity.FromGuid(Guid.NewGuid()), 1024, Identity.FromGuid(Guid.NewGuid()), 0, UploadedAt, "alice");
    SourceFile file = SourceFile.CreateOriginal(sheet.SourceFileId, "blob", "a.pdf", "application/pdf", 1, new string('a', 64), 1);
    SearchIndexBatch batch = new([new SheetIndexEntry(sheet, 1, file, [], [])], [], [new SheetDocumentKey(sheet.BundleId, sheet.Id)], []);

    await Assert.ThrowsAsync<ArgumentException>(() => CreateService(handler).UpdateAsync(batch, TestContext.Current.CancellationToken));
    Assert.Empty(handler.Requests);
  }

  [Fact]
  public async Task UpdateAsync_BundleIndexedAndDeleted_ThrowsArgumentException()
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 1, UploadedAt, "alice");
    SearchIndexBatch batch = new([], [bundle], [], [bundle.Id]);

    await Assert.ThrowsAsync<ArgumentException>(() => CreateService(new RecordingHttpMessageHandler()).UpdateAsync(batch, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateAsync_SolrError_ThrowsHttpRequestException()
  {
    SolrSearchService service = CreateService(new RecordingHttpMessageHandler("{}", HttpStatusCode.BadRequest));

    await Assert.ThrowsAsync<HttpRequestException>(() => service.UpdateAsync(new SearchIndexBatch([], [], [], [Identity.FromGuid(Guid.NewGuid())]), TestContext.Current.CancellationToken));
  }

  private static SheetSearchRequest Request(string query) => new(query, 0, 20, SheetSearchFilters.None);

  private static string Query(Uri uri) => Uri.UnescapeDataString(uri.Query);

  private static List<string> FilterQueries(Uri uri) =>
    uri.Query.TrimStart('?').Split('&')
      .Where(p => p.StartsWith("fq=", StringComparison.Ordinal))
      .Select(p => Uri.UnescapeDataString(p["fq=".Length..]))
      .ToList();

  private static SolrSearchService CreateService(RecordingHttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = SolrCore });
}