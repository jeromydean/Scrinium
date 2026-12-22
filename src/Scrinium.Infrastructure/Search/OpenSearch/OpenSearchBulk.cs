using System.Text;
using System.Text.Json;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Builds <c>_bulk</c> request bodies from a <see cref="SearchIndexBatch"/> and checks their responses
/// (SEARCH-12 spike). Every action carries <c>routing=bundleId</c>.
/// </summary>
public static class OpenSearchBulk
{
  /// <summary>How many failed items an exception message names at most.</summary>
  public const int MaxReportedFailures = 5;

  /// <summary>
  /// Builds the NDJSON body: one <c>index</c> action per bundle and sheet document (bundles first), then
  /// one <c>delete</c> per removed document, each line serialized by <see cref="JsonSerializer"/> and
  /// ending in a newline. Returns <c>null</c> when the batch writes nothing.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="batch"/> is null.</exception>
  /// <exception cref="ArgumentException">A document is both indexed and deleted.</exception>
  public static string? BuildBody(SearchIndexBatch batch)
  {
    ArgumentNullException.ThrowIfNull(batch);

    List<(string Id, string Routing, Dictionary<string, object> Document)> documents =
    [
      .. batch.Bundles.Select(b => (SolrDocumentIds.ForBundle(b.Id), b.Id.Value.ToString(), SolrBundleDocument.From(b))),
      .. batch.Sheets.Select(e => (SolrDocumentIds.ForSheet(e.Sheet.BundleId, e.Sheet.Id), e.Sheet.BundleId.Value.ToString(), SolrSheetDocument.From(e))),
    ];
    List<(string Id, string Routing)> deletes =
    [
      .. batch.BundleDeletes.Select(b => (SolrDocumentIds.ForBundle(b), b.Value.ToString())),
      .. batch.SheetDeletes.Select(k => (SolrDocumentIds.ForSheet(k), k.BundleId.Value.ToString())),
    ];

    // Same rule as Solr's, so the two engines accept the same batches.
    HashSet<string> indexed = documents.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
    if (deletes.Any(d => indexed.Contains(d.Id)))
    {
      throw new ArgumentException("A document cannot be both indexed and removed in one update.", nameof(batch));
    }

    if (documents.Count == 0 && deletes.Count == 0)
    {
      return null;
    }

    StringBuilder body = new();
    foreach ((string id, string routing, Dictionary<string, object> document) in documents)
    {
      AppendLine(body, new { index = new BulkTarget(id, routing) });
      AppendLine(body, document);
    }

    foreach ((string id, string routing) in deletes.Distinct())
    {
      AppendLine(body, new { delete = new BulkTarget(id, routing) });
    }

    return body.ToString();
  }

  /// <summary>
  /// Reads a <c>_bulk</c> response and throws when any item failed. OpenSearch answers 200 even when items
  /// fail, with <c>"errors": true</c> and a status per item; without this check a rejected document would be
  /// lost while its outbox message counts as delivered. A <c>delete</c> of a missing document (404) is not a
  /// failure: the document is gone either way.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="responseJson"/> is null.</exception>
  /// <exception cref="HttpRequestException">An item failed; the message names up to <see cref="MaxReportedFailures"/>.</exception>
  /// <exception cref="JsonException">The response isn't JSON.</exception>
  public static void ThrowIfAnyItemFailed(string responseJson)
  {
    ArgumentNullException.ThrowIfNull(responseJson);

    using (JsonDocument doc = JsonDocument.Parse(responseJson))
    {
      JsonElement root = doc.RootElement;
      if (!root.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array)
      {
        throw new HttpRequestException("The bulk response has no items.");
      }

      List<string> failures = [];
      int failed = 0;
      foreach (JsonElement item in items.EnumerateArray())
      {
        foreach (JsonProperty action in item.EnumerateObject())
        {
          int status = action.Value.TryGetProperty("status", out JsonElement s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 0;
          bool ok = (status >= 200 && status < 300) || (action.Name == "delete" && status == 404);
          if (ok)
          {
            continue;
          }

          failed++;
          if (failures.Count < MaxReportedFailures)
          {
            failures.Add(Describe(action.Name, status, action.Value));
          }
        }
      }

      if (failed > 0)
      {
        throw new HttpRequestException("OpenSearch rejected " + failed + " of " + items.GetArrayLength() + " bulk items: " + string.Join("; ", failures));
      }
    }
  }

  private static string Describe(string action, int status, JsonElement result)
  {
    string id = result.TryGetProperty("_id", out JsonElement idElement) ? idElement.ToString() : "?";
    string reason = result.TryGetProperty("error", out JsonElement error)
      ? error.ValueKind == JsonValueKind.Object && error.TryGetProperty("reason", out JsonElement r) ? r.ToString() : error.ToString()
      : "no reason given";
    return action + " " + id + " (" + status + "): " + reason;
  }

  private static void AppendLine(StringBuilder body, object value) =>
    body.Append(JsonSerializer.Serialize(value)).Append('\n');

  // Serialized as {"_id":"…","routing":"…"}.
  private sealed record BulkTarget(
    [property: System.Text.Json.Serialization.JsonPropertyName("_id")] string Id,
    [property: System.Text.Json.Serialization.JsonPropertyName("routing")] string Routing);
}