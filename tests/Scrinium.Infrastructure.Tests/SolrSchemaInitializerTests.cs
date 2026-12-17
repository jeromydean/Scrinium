using System.Net;
using System.Text.Json;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrSchemaInitializerTests
{
  private static readonly Uri SolrCore = new("http://solr.test/solr/scrinium/");

  [Fact]
  public async Task EnsureSchemaAsync_MissingFields_PostsAddFieldForEach()
  {
    RecordingHttpMessageHandler handler = new("""{"fields":[{"name":"id","type":"string","multiValued":false}]}""");
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(2, handler.Requests.Count);
    (HttpMethod getMethod, Uri getUri, _) = handler.Requests[0];
    Assert.Equal(HttpMethod.Get, getMethod);
    Assert.Equal("/solr/scrinium/schema/fields", getUri.AbsolutePath);

    (HttpMethod postMethod, Uri postUri, string? body) = handler.Requests[1];
    Assert.Equal(HttpMethod.Post, postMethod);
    Assert.Equal("/solr/scrinium/schema", postUri.AbsolutePath);
    using (JsonDocument doc = JsonDocument.Parse(body ?? string.Empty))
    {
      List<JsonElement> added = doc.RootElement.GetProperty("add-field").EnumerateArray().ToList();
      Assert.Equal(SolrSchema.RequiredFields.Count, added.Count);
      JsonElement tokens = Assert.Single(added, f => f.GetProperty("name").GetString() == "allowed_access_tokens");
      Assert.Equal("string", tokens.GetProperty("type").GetString());
      Assert.True(tokens.GetProperty("multiValued").GetBoolean());
    }
  }

  [Fact]
  public async Task EnsureSchemaAsync_AllFieldsPresent_SendsOnlyTheRead()
  {
    string fields = JsonSerializer.Serialize(new
    {
      fields = SolrSchema.RequiredFields.Select(f => new { name = f.Name, type = f.Type, multiValued = f.MultiValued }),
    });
    RecordingHttpMessageHandler handler = new(fields);
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken);

    (HttpMethod method, _, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
  }

  [Fact]
  public async Task EnsureSchemaAsync_GuessedFieldWithoutMultiValued_ThrowsInvalidOperationException()
  {
    // Schemaless mode adds e.g. root_id as text_general and omits multiValued.
    RecordingHttpMessageHandler handler = new("""{"fields":[{"name":"root_id","type":"text_general"}]}""");
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await Assert.ThrowsAsync<InvalidOperationException>(() => initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken));

    Assert.Single(handler.Requests);
  }

  [Fact]
  public async Task EnsureSchemaAsync_ResponseWithoutFields_ThrowsInvalidOperationException()
  {
    RecordingHttpMessageHandler handler = new("{}");
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await Assert.ThrowsAsync<InvalidOperationException>(() => initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task EnsureSchemaAsync_SolrError_ThrowsHttpRequestException()
  {
    RecordingHttpMessageHandler handler = new("{}", HttpStatusCode.InternalServerError);
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await Assert.ThrowsAsync<HttpRequestException>(() => initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Constructor_NullHttpClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SolrSchemaInitializer(null!)); // null! tests the guard.
  }

  private static SolrSchemaInitializer CreateInitializer(RecordingHttpMessageHandler handler)
  {
    return new SolrSchemaInitializer(new HttpClient(handler) { BaseAddress = SolrCore });
  }
}