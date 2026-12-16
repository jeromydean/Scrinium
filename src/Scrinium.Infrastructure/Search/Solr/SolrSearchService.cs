using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Search.Solr;

public class SolrSearchService : ISearchService
{
  private readonly HttpClient _httpClient;

  public SolrSearchService(HttpClient httpClient)
  {
    _httpClient = httpClient;
  }

  public async Task<IEnumerable<Sheet>> SearchSheetsAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    if (tokens == null || !tokens.Any())
    {
      return Enumerable.Empty<Sheet>();
    }

    string tokenFilter = string.Join(" OR ", tokens);
    // Note: We use a simplified search. In production, this would handle more complex queries and security tokens.
    string url = $"/select?q=id:*\\\"\\\"{query}\\\"\\\"*&fq=allowed_access_tokens:({tokenFilter})&wt=json";

    HttpResponseMessage response = await _httpClient.GetAsync(url, ct);
    response.EnsureSuccessStatusCode();

    string jsonResponse = await response.Content.ReadAsStringAsync(ct);
    using (JsonDocument doc = JsonDocument.Parse(jsonResponse))
    {
      // Added comment to test edit
      List<Sheet> sheets = new List<Sheet>();
      if (doc.RootElement.TryGetProperty("response", out JsonElement responseElement) &&
          responseElement.TryGetProperty("docs", out JsonElement docsElement))
      {
        foreach (JsonElement docElem in docsElement.EnumerateArray())
        {
          sheets.Add(ParseSheet(docElem));
        }
      }

      return sheets;
    }
  }

  public async Task<IEnumerable<Bundle>> SearchBundlesAsync(string query, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    if (tokens == null || !tokens.Any())
    {
      return Enumerable.Empty<Bundle>();
    }

    string tokenFilter = string.Join(" OR ", tokens);
    string url = $"/select?q=name:*\\\"\\\"{query}\\\"\\\"*&fq=allowed_access_tokens:({tokenFilter})&wt=json";

    HttpResponseMessage response = await _httpClient.GetAsync(url, ct);
    response.EnsureSuccessStatusCode();

    string jsonResponse = await response.Content.ReadAsStringAsync(ct);
    using JsonDocument doc = JsonDocument.Parse(jsonResponse);

    List<Bundle> bundles = new List<Bundle>();
    if (doc.RootElement.TryGetProperty("response", out JsonElement responseElement) &&
        doc.RootElement.TryGetProperty("docs", out JsonElement docsElement))
    {
      foreach (JsonElement docElem in docsElement.EnumerateArray())
      {
        bundles.Add(ParseBundle(docElem));
      }
    }

    return bundles;
  }

  public async Task IndexSheetAsync(Sheet sheet, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    // Construct the document to be indexed in Solr
    Dictionary<string, object> document = new Dictionary<string, object>
    {
      { "id", sheet.Id.Value.ToString() },
      { "bundle_id", sheet.BundleId.Value.ToString() },
      { "sequence_number", sheet.SequenceNumber },
      { "size_bytes", sheet.SizeBytes },
      { "blob_key", sheet.BlobKey ?? string.Empty },
      { "allowed_access_tokens", sheet.AllowedAccessTokens.ToArray() }
    };

    string json = JsonSerializer.Serialize(document);
    StringContent content = new StringContent(json, Encoding.UTF8, "application/json");

    // Solr update endpoint
    HttpResponseMessage response = await _httpClient.PostAsync("/update?commit=true", content, ct);
    response.EnsureSuccessStatusCode();
  }
  public async Task IndexBundleAsync(Bundle bundle, IEnumerable<string> tokens, CancellationToken ct = default)
  {
    // Construct the document to be indexed in Solr
    Dictionary<string, object> document = new Dictionary<string, object>
    {
      { "id", bundle.Id.Value.ToString() },
      { "name", bundle.Name },
      { "allowed_access_tokens", bundle.AllowedAccessTokens.ToArray() }
    };

    string json = JsonSerializer.Serialize(document);
    StringContent content = new StringContent(json, Encoding.UTF8, "application/json");

    // Solr update endpoint
    HttpResponseMessage response = await _httpClient.PostAsync("/update?commit=true", content, ct);
    response.EnsureSuccessStatusCode();
  }


  public async Task RemoveSheetAsync(Identity sheetId, CancellationToken ct = default)
  {
    object[] deleteCmd = new object[]
    {
      new
      {
        delete = new { type = "del", name = $"id:{sheetId.Value}" }
      }
    };

    string json = JsonSerializer.Serialize(deleteCmd);
    StringContent content = new StringContent(json, Encoding.UTF8, "application/json");

    HttpResponseMessage response = await _httpClient.PostAsync("/update?commit=true", content, ct);
    response.EnsureSuccessStatusCode();
  }

  private static Sheet ParseSheet(JsonElement element)
  {
    // Using the constructor as properties are private set
    Identity id = new Identity(Guid.Parse(element.GetProperty("id").GetString()!));
    Identity bundleId = new Identity(Guid.Parse(element.GetProperty("bundle_id").GetString()!));
    int sequenceNumber = element.TryGetProperty("sequence_number", out JsonElement seq) ? seq.GetInt32() : 0;
    long sizeBytes = element.TryGetProperty("size_bytes", out JsonElement size) ? size.GetInt64() : 0;

    Sheet sheet = new Sheet(id, bundleId, sequenceNumber, sizeBytes);
    if (element.TryGetProperty("blob_key", out JsonElement blobKey))
    {
      sheet.SetBlobKey(blobKey.GetString() ?? string.Empty);
    }
    return sheet;
  }

  private static Bundle ParseBundle(JsonElement element)
  {
    Identity id = new Identity(Guid.Parse(element.GetProperty("id").GetString()!));
    string name = element.GetProperty("name").GetString() ?? string.Empty;

    // Note: CreatedAt and UpdatedAt are not currently indexed/retrieved in this simplified version
    return new Bundle(id, name);
  }
}