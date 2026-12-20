using System.Text.Json;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Containers.Tests;

// SolrSchemaInitializer against a real core made from Solr's _default configset, as the Worker runs it.
public sealed class SolrSchemaTests
{
  private readonly SolrFixture _solr;

  public SolrSchemaTests(SolrFixture solr)
  {
    _solr = solr;
  }

  [ContainerFact]
  public async Task EnsureSchemaAsync_FreshCore_AddsEveryRequiredFieldWithItsType()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    SolrTestCore core = await _solr.CoreForAsync(GetType(), ct);
    using (HttpClient client = core.CreateClient())
    {
      await new SolrSchemaInitializer(client).EnsureSchemaAsync(ct);

      Dictionary<string, JsonElement> fields = await ReadFieldsAsync(client, ct);
      Assert.All(SolrSchema.RequiredFields, required =>
      {
        Assert.True(fields.TryGetValue(required.Name, out JsonElement field), "Missing field " + required.Name);
        Assert.Equal(required.Type, field.GetProperty("type").GetString());
        bool multiValued = field.TryGetProperty("multiValued", out JsonElement value) && value.ValueKind == JsonValueKind.True;
        Assert.Equal(required.MultiValued, multiValued);
      });
      Assert.All(SolrSchema.RetiredFields, retired => Assert.False(fields.ContainsKey(retired)));
    }
  }

  [ContainerFact]
  public async Task EnsureSchemaAsync_SecondRun_ChangesNothing()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    SolrTestCore core = await _solr.CoreForAsync(GetType(), ct);
    using (HttpClient client = core.CreateClient())
    {
      SolrSchemaInitializer initializer = new(client);
      await initializer.EnsureSchemaAsync(ct);
      string before = await ReadSchemaAsync(client, ct);

      await initializer.EnsureSchemaAsync(ct);

      Assert.Equal(before, await ReadSchemaAsync(client, ct));
    }
  }

  private static async Task<Dictionary<string, JsonElement>> ReadFieldsAsync(HttpClient client, CancellationToken ct)
  {
    using (JsonDocument doc = JsonDocument.Parse(await client.GetStringAsync("schema/fields?wt=json", ct)))
    {
      return doc.RootElement.GetProperty("fields").EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString() ?? string.Empty, f => f.Clone());
    }
  }

  // The whole schema without the response header (which carries the query time).
  private static async Task<string> ReadSchemaAsync(HttpClient client, CancellationToken ct)
  {
    using (JsonDocument doc = JsonDocument.Parse(await client.GetStringAsync("schema?wt=json", ct)))
    {
      return doc.RootElement.GetProperty("schema").GetRawText();
    }
  }
}