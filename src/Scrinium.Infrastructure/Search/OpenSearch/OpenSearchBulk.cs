using System.Text;
using System.Text.Json;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Builds <c>_bulk</c> request bodies from a <see cref="SearchIndexBatch"/> and checks their responses.
/// Every action carries <c>routing=bundleId</c>. A batch's bundle deletes are not in the bulk body: they
/// need a <c>_delete_by_query</c> (see <see cref="OpenSearchSearchService.UpdateAsync(SearchIndexBatch, Core.Search.IndexTargets, CancellationToken)"/>).
/// </summary>
public static class OpenSearchBulk
{
  /// <summary>How many failed items an exception message names at most.</summary>
  public const int MaxReportedFailures = 5;

  /// <summary>
  /// Builds the NDJSON body: one <c>index</c> action per sheet document and bundle entry, then one <c>delete</c> per
  /// removed one, each line serialized by <see cref="JsonSerializer"/> and ending in a newline.
  /// Returns <c>null</c> when the batch indexes and deletes no document.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="batch"/> is null.</exception>
  /// <exception cref="ArgumentException">A document is both indexed and deleted.</exception>
  public static string? BuildBody(SearchIndexBatch batch) => Build(batch, [null]);

  /// <summary>
  /// Builds the NDJSON body for the node's <c>_bulk</c> that writes the batch to every index in
  /// <paramref name="indexes"/> (ADMIN-1: the live alias and a rebuild's target): each action is repeated per
  /// index with its <c>_index</c>. Returns <c>null</c> when the batch indexes and deletes no document.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="indexes"/> is empty or has a blank name, or a document is both indexed and deleted.</exception>
  public static string? BuildBody(SearchIndexBatch batch, IReadOnlyList<string> indexes)
  {
    ArgumentNullException.ThrowIfNull(indexes);
    if (indexes.Count == 0 || indexes.Any(string.IsNullOrWhiteSpace))
    {
      throw new ArgumentException("Name at least one index, none blank.", nameof(indexes));
    }

    return Build(batch, [.. indexes.Distinct(StringComparer.Ordinal)]);
  }

  private static string? Build(SearchIndexBatch batch, IReadOnlyList<string?> indexes)
  {
    ArgumentNullException.ThrowIfNull(batch);

    List<(string Id, string Routing, Dictionary<string, object> Document)> documents =
    [
      .. batch.Sheets.Select(e => (OpenSearchDocumentIds.ForSheet(e.Sheet.BundleId, e.Sheet.Id), e.Sheet.BundleId.Value.ToString(), OpenSearchSheetDocument.From(e))),
      .. batch.Bundles.Select(b => (OpenSearchDocumentIds.ForBundle(b.BundleId), b.BundleId.Value.ToString(), OpenSearchBundleDocument.From(b))),
    ];
    List<(string Id, string Routing)> deletes =
    [
      .. batch.SheetDeletes.Select(k => (OpenSearchDocumentIds.ForSheet(k), k.BundleId.Value.ToString())),
      .. batch.BundleEntryDeletes.Select(id => (OpenSearchDocumentIds.ForBundle(id), id.Value.ToString())),
    ];

    // Indexing and deleting one document in one bulk would depend on the order of the lines.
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
    foreach (string? index in indexes)
    {
      foreach ((string id, string routing, Dictionary<string, object> document) in documents)
      {
        AppendLine(body, new { index = new BulkTarget(index, id, routing) });
        AppendLine(body, document);
      }

      foreach ((string id, string routing) in deletes.Distinct())
      {
        AppendLine(body, new { delete = new BulkTarget(index, id, routing) });
      }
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
    string index = result.TryGetProperty("_index", out JsonElement indexElement) ? " in " + indexElement : string.Empty;
    return action + " " + id + index + " (" + status + "): " + reason;
  }

  private static void AppendLine(StringBuilder body, object value) =>
    body.Append(JsonSerializer.Serialize(value)).Append('\n');

  // Serialized as {"_index":"…","_id":"…","routing":"…"}, without _index when the body is sent to an index's own _bulk.
  private sealed record BulkTarget(
    [property: System.Text.Json.Serialization.JsonPropertyName("_index"), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Index,
    [property: System.Text.Json.Serialization.JsonPropertyName("_id")] string Id,
    [property: System.Text.Json.Serialization.JsonPropertyName("routing")] string Routing);
}