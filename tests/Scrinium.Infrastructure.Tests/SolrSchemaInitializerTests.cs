using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrSchemaInitializerTests
{
  private static readonly Uri SolrCore = new("http://solr.test/solr/scrinium/");

  // What /schema/fieldtypes returns for a core that has the required text_filename type, as Solr writes it.
  private static readonly string MatchingFieldTypes = new JsonObject
  {
    ["fieldTypes"] = new JsonArray(
      new JsonObject { ["name"] = "string", ["class"] = "solr.StrField" },
      new JsonObject
      {
        ["name"] = SolrSchema.FileNameType.Name,
        ["class"] = SolrSchema.FileNameType.Class,
        ["analyzer"] = SolrSchema.FileNameType.Analyzer?.DeepClone(),
      }),
  }.ToJsonString();

  private const string FieldTypesWithoutFileName = """{"fieldTypes":[{"name":"string","class":"solr.StrField"}]}""";

  [Fact]
  public async Task EnsureSchemaAsync_MissingFields_PostsAddFieldForEach()
  {
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("""{"fields":[{"name":"id","type":"string","multiValued":false}]}""");
    handler.ResponseBodies.Enqueue(FieldTypesWithoutFileName);
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(3, handler.Requests.Count);
    (HttpMethod getMethod, Uri getUri, _) = handler.Requests[0];
    Assert.Equal(HttpMethod.Get, getMethod);
    Assert.Equal("/solr/scrinium/schema/fields", getUri.AbsolutePath);
    Assert.Equal("/solr/scrinium/schema/fieldtypes", handler.Requests[1].Uri.AbsolutePath);

    (HttpMethod postMethod, Uri postUri, string? body) = handler.Requests[2];
    Assert.Equal(HttpMethod.Post, postMethod);
    Assert.Equal("/solr/scrinium/schema", postUri.AbsolutePath);
    using (JsonDocument doc = JsonDocument.Parse(body ?? string.Empty))
    {
      List<JsonElement> added = doc.RootElement.GetProperty("add-field").EnumerateArray().ToList();
      Assert.Equal(SolrSchema.RequiredFields.Count, added.Count);
      JsonElement tokens = Assert.Single(added, f => f.GetProperty("name").GetString() == "allowed_access_tokens");
      Assert.Equal("string", tokens.GetProperty("type").GetString());
      Assert.True(tokens.GetProperty("multiValued").GetBoolean());
      JsonElement type = Assert.Single(doc.RootElement.GetProperty("add-field-type").EnumerateArray());
      Assert.Equal("text_filename", type.GetProperty("name").GetString());
    }
  }

  [Fact]
  public async Task EnsureSchemaAsync_AllFieldsAndTypesPresent_SendsOnlyTheReads()
  {
    string fields = JsonSerializer.Serialize(new
    {
      fields = SolrSchema.RequiredFields.Select(f => new { name = f.Name, type = f.Type, multiValued = f.MultiValued }),
    });
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue(fields);
    handler.ResponseBodies.Enqueue(MatchingFieldTypes);
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(2, handler.Requests.Count);
    Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
  }

  [Fact]
  public async Task EnsureSchemaAsync_GuessedFieldWithoutMultiValued_ThrowsInvalidOperationException()
  {
    // Schemaless mode adds e.g. bundle_id as text_general and omits multiValued.
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("""{"fields":[{"name":"bundle_id","type":"text_general"}]}""");
    handler.ResponseBodies.Enqueue(MatchingFieldTypes);
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await Assert.ThrowsAsync<InvalidOperationException>(() => initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken));

    // Only the two reads: nothing is changed.
    Assert.Equal(2, handler.Requests.Count);
    Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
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
  public async Task EnsureSchemaAsync_Conflict_MessageNamesTheRebuildCommand()
  {
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("""{"fields":[{"name":"bundle_id","type":"text_general"}]}""");
    handler.ResponseBodies.Enqueue(MatchingFieldTypes);
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
      () => initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken));

    Assert.Contains("dotnet run --project src/Scrinium.Worker -- rebuild-search-index", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task EnsureSchemaAsync_MissingFieldType_AddsTypeBeforeFields()
  {
    SolrFieldTypeDefinition fileNameType = new("text_filename", "solr.TextField", new JsonObject { ["tokenizer"] = new JsonObject { ["class"] = "solr.StandardTokenizerFactory" } });
    SolrSchemaModel model = new([fileNameType], [new SolrFieldDefinition("file_name", "text_filename")], []);
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("""{"fields":[{"name":"id","type":"string"}]}""");
    handler.ResponseBodies.Enqueue("""{"fieldTypes":[{"name":"string","class":"solr.StrField"}]}""");
    SolrSchemaInitializer initializer = new(new HttpClient(handler) { BaseAddress = SolrCore }, model);

    await initializer.EnsureSchemaAsync(TestContext.Current.CancellationToken);

    Assert.Equal(
      ["/solr/scrinium/schema/fields", "/solr/scrinium/schema/fieldtypes", "/solr/scrinium/schema"],
      handler.Requests.Select(r => r.Uri.AbsolutePath));
    using (JsonDocument doc = JsonDocument.Parse(handler.Requests[2].Body ?? string.Empty))
    {
      Assert.Equal(["add-field-type", "add-field"], doc.RootElement.EnumerateObject().Select(p => p.Name));
      JsonElement type = Assert.Single(doc.RootElement.GetProperty("add-field-type").EnumerateArray());
      Assert.Equal("solr.TextField", type.GetProperty("class").GetString());
      Assert.Equal("solr.StandardTokenizerFactory", type.GetProperty("analyzer").GetProperty("tokenizer").GetProperty("class").GetString());
    }
  }

  [Fact]
  public async Task ResetAsync_CoreWithRetiredAndGuessedFields_DeletesAllDocumentsThenSendsOneSchemaRequest()
  {
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("{}");
    handler.ResponseBodies.Enqueue("""
      {"fields":[
        {"name":"id","type":"string"},
        {"name":"name","type":"text_general"},
        {"name":"bundle_id","type":"text_general"}
      ]}
      """);
    handler.ResponseBodies.Enqueue(MatchingFieldTypes);
    handler.ResponseBodies.Enqueue("""{"copyFields":[{"source":"name","dest":"name_str"},{"source":"_text_","dest":"other"}]}""");
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await initializer.ResetAsync(TestContext.Current.CancellationToken);

    Assert.Equal(5, handler.Requests.Count);
    (HttpMethod deleteMethod, Uri deleteUri, string? deleteBody) = handler.Requests[0];
    Assert.Equal(HttpMethod.Post, deleteMethod);
    Assert.Equal("/solr/scrinium/update", deleteUri.AbsolutePath);
    Assert.Equal("?commit=true", deleteUri.Query);
    Assert.Equal("""{"delete":{"query":"*:*"}}""", deleteBody);

    Assert.Equal("/solr/scrinium/schema/fields", handler.Requests[1].Uri.AbsolutePath);
    Assert.Equal("/solr/scrinium/schema/fieldtypes", handler.Requests[2].Uri.AbsolutePath);
    Assert.Equal("/solr/scrinium/schema/copyfields", handler.Requests[3].Uri.AbsolutePath);

    (HttpMethod schemaMethod, Uri schemaUri, string? schemaBody) = handler.Requests[4];
    Assert.Equal(HttpMethod.Post, schemaMethod);
    Assert.Equal("/solr/scrinium/schema", schemaUri.AbsolutePath);
    using (JsonDocument doc = JsonDocument.Parse(schemaBody ?? string.Empty))
    {
      JsonElement root = doc.RootElement;
      Assert.Equal(["delete-copy-field", "delete-field", "add-field", "replace-field"], root.EnumerateObject().Select(p => p.Name));
      JsonElement copy = Assert.Single(root.GetProperty("delete-copy-field").EnumerateArray());
      Assert.Equal(("name", "name_str"), (copy.GetProperty("source").GetString(), copy.GetProperty("dest").GetString()));
      JsonElement deleted = Assert.Single(root.GetProperty("delete-field").EnumerateArray());
      Assert.Equal("name", deleted.GetProperty("name").GetString());
      JsonElement replaced = Assert.Single(root.GetProperty("replace-field").EnumerateArray());
      Assert.Equal(("bundle_id", "string"), (replaced.GetProperty("name").GetString(), replaced.GetProperty("type").GetString()));
      Assert.Equal(SolrSchema.RequiredFields.Count - 1, root.GetProperty("add-field").GetArrayLength());
    }
  }

  [Fact]
  public async Task ResetAsync_MatchingCore_SendsNoSchemaRequest()
  {
    string fields = JsonSerializer.Serialize(new
    {
      fields = SolrSchema.RequiredFields.Select(f => new { name = f.Name, type = f.Type, multiValued = f.MultiValued }),
    });
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("{}");
    handler.ResponseBodies.Enqueue(fields);
    handler.ResponseBodies.Enqueue(MatchingFieldTypes);
    handler.ResponseBodies.Enqueue("""{"copyFields":[]}""");
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await initializer.ResetAsync(TestContext.Current.CancellationToken);

    Assert.Equal(4, handler.Requests.Count);
    Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post && r.Uri.AbsolutePath == "/solr/scrinium/schema");
    Assert.Equal("/solr/scrinium/update", handler.Requests[0].Uri.AbsolutePath);
  }

  [Fact]
  public async Task ResetAsync_SolrError_ThrowsHttpRequestExceptionAfterTheDelete()
  {
    RecordingHttpMessageHandler handler = new("{}", HttpStatusCode.InternalServerError);
    SolrSchemaInitializer initializer = CreateInitializer(handler);

    await Assert.ThrowsAsync<HttpRequestException>(() => initializer.ResetAsync(TestContext.Current.CancellationToken));

    (_, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal("/solr/scrinium/update", uri.AbsolutePath);
  }

  [Fact]
  public void Constructor_NullSchema_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new SolrSchemaInitializer(new HttpClient(), null!)); // null! tests the guard.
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