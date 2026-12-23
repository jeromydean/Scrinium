using System.Net;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

public sealed class ScriniumApiClientMetadataTests
{
  private static readonly Uri Api = new("http://api.test/");
  private static readonly Guid TypeId = Guid.Parse("0198a3b4-0000-7000-8000-000000000001");
  private static readonly Guid TagId = Guid.Parse("0198a3b4-0000-7000-8000-000000000002");

  private const string TagsJson = """
    [{"id":"0198a3b4-0000-7000-8000-000000000002","name":"Finance","color":"teal","description":"Money","archived":false},
     {"id":"0198a3b4-0000-7000-8000-000000000003","name":"Old","color":"red","description":null,"archived":true}]
    """;

  private const string TypesJson = """
    [{"id":"0198a3b4-0000-7000-8000-000000000001","name":"Contract","description":null,"archived":false}]
    """;

  [Fact]
  public async Task SearchAsync_TypeTagAndNoTypeFilters_BecomeRepeatedParameters()
  {
    RecordingHttpMessageHandler handler = new("""{"total":0,"offset":0,"limit":50,"hits":[]}""");
    SearchFilters filters = new() { DocumentTypeIds = [TypeId], IncludeUntyped = true, TagIds = [TagId] };

    await CreateClient(handler).SearchAsync("x", filters, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal(
      "http://api.test/api/search?q=x&offset=0&limit=50&documentType=0198a3b4-0000-7000-8000-000000000001&documentType=none"
      + "&tag=0198a3b4-0000-7000-8000-000000000002",
      Assert.Single(handler.Requests).Uri.AbsoluteUri);
  }

  [Fact]
  public async Task SearchAsync_HitWithTypeAndTags_ReadsThem()
  {
    RecordingHttpMessageHandler handler = new("""
      {"total":1,"offset":0,"limit":50,"hits":[{"sheetId":"11111111-1111-1111-1111-111111111111","bundleId":"22222222-2222-2222-2222-222222222222",
       "pageNumber":1,"documentNumber":5,"title":"Lease","documentType":{"id":"0198a3b4-0000-7000-8000-000000000001","name":"Contract"},
       "tags":[{"id":"0198a3b4-0000-7000-8000-000000000002","name":"Finance","color":"teal"}]}]}
      """);

    SearchPage page = await CreateClient(handler).SearchAsync("x", SearchFilters.None, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    SearchHit hit = Assert.Single(page.Hits);
    Assert.Equal(new HitDocumentType(TypeId, "Contract"), hit.DocumentType);
    Assert.Equal([new HitTag(TagId, "Finance", "teal")], hit.Tags ?? []);
  }

  [Fact]
  public async Task GetTagsAsync_NoCopy_ReturnsTheListWithArchivedAndItsETag()
  {
    ListHttpMessageHandler handler = new(TagsJson, Quote("abc"));

    MetadataList<TagSummary>? list = await CreateClient(handler).GetTagsAsync(null, TestContext.Current.CancellationToken);

    Assert.NotNull(list);
    Assert.Equal(Quote("abc"), list.ETag);
    Assert.Equal(new TagSummary(TagId, "Finance", "teal", "Money", false), list.Items[0]);
    Assert.True(list.Items[1].Archived);
    Assert.Equal(("/api/tags?includeArchived=true", (string?)null), Assert.Single(handler.Requests));
  }

  [Fact]
  public async Task GetTagsAsync_CurrentCopy_SendsIfNoneMatchAndReturnsNullOn304()
  {
    ListHttpMessageHandler handler = new(TagsJson, Quote("abc"));

    MetadataList<TagSummary>? list = await CreateClient(handler).GetTagsAsync(Quote("abc"), TestContext.Current.CancellationToken);

    Assert.Null(list);
    Assert.Equal(Quote("abc"), Assert.Single(handler.Requests).IfNoneMatch);
  }

  [Fact]
  public async Task GetDocumentTypesAsync_StaleCopy_ReturnsTheNewList()
  {
    ListHttpMessageHandler handler = new(TypesJson, Quote("new"));

    MetadataList<DocumentTypeSummary>? list = await CreateClient(handler).GetDocumentTypesAsync(Quote("old"), TestContext.Current.CancellationToken);

    Assert.NotNull(list);
    Assert.Equal(new DocumentTypeSummary(TypeId, "Contract", null, false), Assert.Single(list.Items));
    Assert.Equal("/api/document-types?includeArchived=true", Assert.Single(handler.Requests).PathAndQuery);
  }

  [Fact]
  public async Task GetTagsAsync_ServerError_ThrowsScriniumApiException()
  {
    ListHttpMessageHandler handler = new("{}", Quote("x"), HttpStatusCode.InternalServerError);

    ScriniumApiException error = await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetTagsAsync(null, TestContext.Current.CancellationToken));

    Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
  }

  [Fact]
  public async Task GetTagsAsync_EntryWithoutName_IsUnreadable()
  {
    ListHttpMessageHandler handler = new("""[{"id":"0198a3b4-0000-7000-8000-000000000002","color":"teal","archived":false}]""", Quote("x"));

    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetTagsAsync(null, TestContext.Current.CancellationToken));
  }

  // An entity tag is a quoted string, e.g. "abc" with its quotes.
  private static string Quote(string value) => string.Concat("\u0022", value, "\u0022");

  private static ScriniumApiClient CreateClient(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, new FakeTimeProvider());
}