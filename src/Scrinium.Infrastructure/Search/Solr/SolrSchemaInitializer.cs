using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// Brings the core's schema to a <see cref="SolrSchemaModel"/> (by default <see cref="SolrSchema.Current"/>)
/// through Solr's Schema API. The <see cref="HttpClient.BaseAddress"/> must point at the core, like
/// <see cref="SolrSearchService"/>'s.
/// </summary>
public sealed class SolrSchemaInitializer : ISearchSchemaInitializer
{
  private const string FieldsUrl = "schema/fields?wt=json";
  private const string FieldTypesUrl = "schema/fieldtypes?wt=json";
  private const string CopyFieldsUrl = "schema/copyfields?wt=json";
  private const string SchemaUrl = "schema";
  private const string UpdateUrl = "update?commit=true";

  private readonly HttpClient _httpClient;
  private readonly SolrSchemaModel _schema;

  /// <summary>Creates an initializer for <see cref="SolrSchema.Current"/>.</summary>
  /// <param name="httpClient">A client whose base address is the core.</param>
  [ActivatorUtilitiesConstructor]
  public SolrSchemaInitializer(HttpClient httpClient)
    : this(httpClient, SolrSchema.Current)
  {
  }

  /// <summary>Creates an initializer for another schema (tests).</summary>
  /// <param name="httpClient">A client whose base address is the core.</param>
  /// <param name="schema">The schema to bring the core to.</param>
  public SolrSchemaInitializer(HttpClient httpClient, SolrSchemaModel schema)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentNullException.ThrowIfNull(schema);
    _httpClient = httpClient;
    _schema = schema;
  }

  public async Task EnsureSchemaAsync(CancellationToken ct = default)
  {
    IReadOnlyList<SolrFieldDefinition> fields = await GetFieldsAsync(ct);
    IReadOnlyList<SolrFieldTypeDefinition> fieldTypes = await GetFieldTypesIfNeededAsync(ct);
    SolrSchemaPlan plan = _schema.PlanEnsure(fields, fieldTypes);
    await SendPlanAsync(plan, ct);
  }

  public async Task ResetAsync(CancellationToken ct = default)
  {
    // Deleting every document and committing drops all segments, so no field holds data afterwards
    // and Solr accepts replacing a field's type.
    string deleteAll = JsonSerializer.Serialize(new { delete = new { query = "*:*" } });
    await PostAsync(UpdateUrl, deleteAll, ct);

    IReadOnlyList<SolrFieldDefinition> fields = await GetFieldsAsync(ct);
    IReadOnlyList<SolrFieldTypeDefinition> fieldTypes = await GetFieldTypesIfNeededAsync(ct);
    IReadOnlyList<SolrCopyFieldDefinition> copyFields = await GetCopyFieldsAsync(ct);
    SolrSchemaPlan plan = _schema.PlanRebuild(fields, fieldTypes, copyFields);
    await SendPlanAsync(plan, ct);
  }

  private async Task SendPlanAsync(SolrSchemaPlan plan, CancellationToken ct)
  {
    if (plan.IsEmpty)
    {
      return;
    }

    // JsonObject keeps the command order, which Solr follows.
    JsonObject body = new();
    foreach (KeyValuePair<string, object[]> command in plan.ToCommands())
    {
      body[command.Key] = JsonSerializer.SerializeToNode(command.Value);
    }

    await PostAsync(SchemaUrl, body.ToJsonString(), ct);
  }

  private async Task PostAsync(string url, string json, CancellationToken ct)
  {
    using (StringContent content = new(json, Encoding.UTF8, "application/json"))
    using (HttpResponseMessage response = await _httpClient.PostAsync(url, content, ct))
    {
      response.EnsureSuccessStatusCode();
    }
  }

  private Task<IReadOnlyList<SolrFieldDefinition>> GetFieldsAsync(CancellationToken ct) =>
    GetListAsync(FieldsUrl, "fields", ParseField, ct);

  private async Task<IReadOnlyList<SolrFieldTypeDefinition>> GetFieldTypesIfNeededAsync(CancellationToken ct)
  {
    // Only types the schema requires are compared; skip the read when it requires none.
    if (_schema.FieldTypes.Count == 0)
    {
      return [];
    }

    return await GetListAsync(FieldTypesUrl, "fieldTypes", ParseFieldType, ct);
  }

  private Task<IReadOnlyList<SolrCopyFieldDefinition>> GetCopyFieldsAsync(CancellationToken ct) =>
    GetListAsync(CopyFieldsUrl, "copyFields", ParseCopyField, ct);

  private async Task<IReadOnlyList<T>> GetListAsync<T>(string url, string property, Func<JsonElement, T> parse, CancellationToken ct)
  {
    using (HttpResponseMessage response = await _httpClient.GetAsync(url, ct))
    {
      response.EnsureSuccessStatusCode();
      string json = await response.Content.ReadAsStringAsync(ct);

      using (JsonDocument doc = JsonDocument.Parse(json))
      {
        if (!doc.RootElement.TryGetProperty(property, out JsonElement items) || items.ValueKind != JsonValueKind.Array)
        {
          throw new InvalidOperationException($"The Solr schema response has no '{property}' array.");
        }

        return items.EnumerateArray().Select(parse).ToList();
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

  private static SolrFieldTypeDefinition ParseFieldType(JsonElement fieldType)
  {
    string name = fieldType.GetProperty("name").GetString() ?? string.Empty;
    string typeClass = fieldType.GetProperty("class").GetString() ?? string.Empty;
    JsonObject? analyzer = fieldType.TryGetProperty("analyzer", out JsonElement value) && value.ValueKind == JsonValueKind.Object
      ? JsonNode.Parse(value.GetRawText())?.AsObject()
      : null;
    return new SolrFieldTypeDefinition(name, typeClass, analyzer);
  }

  private static SolrCopyFieldDefinition ParseCopyField(JsonElement copyField)
  {
    string source = copyField.GetProperty("source").GetString() ?? string.Empty;
    string dest = copyField.GetProperty("dest").GetString() ?? string.Empty;
    return new SolrCopyFieldDefinition(source, dest);
  }
}