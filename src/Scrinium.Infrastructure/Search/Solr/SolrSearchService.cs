using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.Solr;

public class SolrSearchService : ISearchService
{
  private readonly HttpClient _httpClient;
  private readonly string _baseUrl;

  public SolrSearchService(HttpClient httpClient, string baseUrl)
  {
    _httpClient = httpClient;
    _baseUrl = baseUrl.TrimEnd('/');
  }

  public async Task<IEnumerable<Sheet>> SearchSheetsAsync(string query, CancellationToken ct = default)
  {
    // Solr query: q=content:*\"query\"
    string url = $"{_baseUrl}/select?q=content:*\"{query}\"&wt=json";
    
    HttpResponseMessage response = await _httpClient.GetAsync(url, ct);
    response.EnsureSuccessStatusCode();

    string jsonResponse = await response.Content.ReadAsStringAsync(ct);
    using JsonDocument doc = JsonDocument.Parse(jsonResponse);
    
    // Note: In a real implementation, we would map Solr documents to Sheet models.
    // This is a simplified version for demonstration.
    return new List<Sheet>(); 
  }

  public async Task<IEnumerable<Bundle>> SearchBundlesAsync(string query, CancellationToken ct = default)
  {
    string url = $"{_baseUrl}/select?q=name:*\"{query}\"&wt=json";

    HttpResponseMessage response = await _httpClient.GetAsync(url, ct);
    response.EnsureSuccessStatusCode();

    string jsonResponse = await response.Content.ReadAsStringAsync(ct);
    using JsonDocument doc = JsonDocument.Parse(jsonResponse);

    return new List<Bundle>();
  }
}
