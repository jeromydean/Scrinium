using System.Text;
using System.Text.Json;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// Adds the explicit sheet fields (<see cref="SolrSchema.RequiredFields"/>) through Solr's Schema API.
/// The <see cref="HttpClient.BaseAddress"/> must point at the core, like <see cref="SolrSearchService"/>'s.
/// </summary>
public sealed class SolrSchemaInitializer : ISearchSchemaInitializer
{
  private const string FieldsUrl = "schema/fields?wt=json";
  private const string SchemaUrl = "schema";

  private readonly HttpClient _httpClient;

  public SolrSchemaInitializer(HttpClient httpClient)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    _httpClient = httpClient;
  }

  public async Task EnsureSchemaAsync(CancellationToken ct = default)
  {
    IReadOnlyList<SolrFieldDefinition> existing = await GetFieldsAsync(ct);
    IReadOnlyList<SolrFieldDefinition> toAdd = SolrSchema.GetFieldsToAdd(existing);
    if (toAdd.Count == 0)
    {
      return;
    }

    Dictionary<string, object> body = new()
    {
      ["add-field"] = toAdd.Select(f => new { name = f.Name, type = f.Type, multiValued = f.MultiValued, indexed = true, stored = true }).ToArray(),
    };

    string json = JsonSerializer.Serialize(body);
    using (StringContent content = new(json, Encoding.UTF8, "application/json"))
    using (HttpResponseMessage response = await _httpClient.PostAsync(SchemaUrl, content, ct))
    {
      response.EnsureSuccessStatusCode();
    }
  }

  private async Task<IReadOnlyList<SolrFieldDefinition>> GetFieldsAsync(CancellationToken ct)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync(FieldsUrl, ct))
    {
      response.EnsureSuccessStatusCode();
      string json = await response.Content.ReadAsStringAsync(ct);

      using (JsonDocument doc = JsonDocument.Parse(json))
      {
        if (!doc.RootElement.TryGetProperty("fields", out JsonElement fields) || fields.ValueKind != JsonValueKind.Array)
        {
          throw new InvalidOperationException("The Solr schema response has no 'fields' array.");
        }

        return fields.EnumerateArray().Select(ParseField).ToList();
      }
    }
  }

  private static SolrFieldDefinition ParseField(JsonElement field)
  {
    string name = field.GetProperty("name").GetString() ?? string.Empty;
    string type = field.GetProperty("type").GetString() ?? string.Empty;

    // Solr omits multiValued when the field doesn't set it.
    bool multiValued = field.TryGetProperty("multiValued", out JsonElement value) && value.ValueKind == JsonValueKind.True;
    return new SolrFieldDefinition(name, type, multiValued);
  }
}