using System.Net;
using System.Text;
using System.Text.Json;
using Scrinium.Core.Models;
using Scrinium.Core.Search;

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
  /// The most bytes one body holds (ISSUE-21), well under the 100 MB OpenSearch accepts. A document with a bigger
  /// action is sent alone.
  /// </summary>
  public const int MaxBodyBytes = 10 * 1024 * 1024;

  /// <summary>
  /// Builds the NDJSON bodies for one index's own <c>_bulk</c>: one <c>index</c> action per sheet document and bundle entry, then one <c>delete</c> per
  /// removed one, each line serialized by <see cref="JsonSerializer"/> and ending in a newline.
  /// Each body is built when it is read, so only one is in memory at a time. There are none when the batch indexes
  /// and deletes no document.
  /// </summary>
  /// <param name="batch">The batch.</param>
  /// <param name="maxBytes">The most bytes a body holds, unless it holds a single action.</param>
  /// <exception cref="ArgumentNullException"><paramref name="batch"/> is null.</exception>
  /// <exception cref="ArgumentException">A document is both indexed and deleted.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is below 1.</exception>
  public static IEnumerable<string> BuildBodies(SearchIndexBatch batch, int maxBytes = MaxBodyBytes) => Build(batch, [null], maxBytes);

  /// <summary>
  /// Builds the NDJSON bodies for the node's <c>_bulk</c> that writes the batch to every index in
  /// <paramref name="indexes"/> (ADMIN-1: the live alias and a rebuild's target): each action is repeated per
  /// index with its <c>_index</c>. Otherwise like <see cref="BuildBodies(SearchIndexBatch, int)"/>.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="indexes"/> is empty or has a blank name, or a document is both indexed and deleted.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxBytes"/> is below 1.</exception>
  public static IEnumerable<string> BuildBodies(SearchIndexBatch batch, IReadOnlyList<string> indexes, int maxBytes = MaxBodyBytes)
  {
    ArgumentNullException.ThrowIfNull(indexes);
    if (indexes.Count == 0 || indexes.Any(string.IsNullOrWhiteSpace))
    {
      throw new ArgumentException("Name at least one index, none blank.", nameof(indexes));
    }

    return Build(batch, [.. indexes.Distinct(StringComparer.Ordinal)], maxBytes);
  }

  // Checks everything now; the bodies themselves are built as they are read.
  private static IEnumerable<string> Build(SearchIndexBatch batch, IReadOnlyList<string?> indexes, int maxBytes)
  {
    ArgumentNullException.ThrowIfNull(batch);
    ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);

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

    return Split(Actions(documents, [.. deletes.Distinct()], indexes), maxBytes);
  }

  // One string per action: its line and, when it indexes, its document's line, which must stay in the same body.
  private static IEnumerable<string> Actions(
    List<(string Id, string Routing, Dictionary<string, object> Document)> documents,
    List<(string Id, string Routing)> deletes,
    IReadOnlyList<string?> indexes)
  {
    foreach (string? index in indexes)
    {
      foreach ((string id, string routing, Dictionary<string, object> document) in documents)
      {
        yield return Line(new { index = new BulkTarget(index, id, routing) }) + Line(document);
      }

      foreach ((string id, string routing) in deletes)
      {
        yield return Line(new { delete = new BulkTarget(index, id, routing) });
      }
    }
  }

  private static IEnumerable<string> Split(IEnumerable<string> actions, int maxBytes)
  {
    StringBuilder body = new();
    long bytes = 0;
    foreach (string action in actions)
    {
      int actionBytes = Encoding.UTF8.GetByteCount(action);
      if (body.Length > 0 && bytes + actionBytes > maxBytes)
      {
        yield return body.ToString();
        body.Clear();
        bytes = 0;
      }

      body.Append(action);
      bytes += actionBytes;
    }

    if (body.Length > 0)
    {
      yield return body.ToString();
    }
  }

  /// <summary>
  /// Reads a <c>_bulk</c> response and throws when any item failed. OpenSearch answers 200 even when items
  /// fail, with <c>"errors": true</c> and a status per item; without this check a rejected document would be
  /// lost while its outbox message counts as delivered. A <c>delete</c> of a missing document (404) is not a
  /// failure: the document is gone either way.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="responseJson"/> is null.</exception>
  /// <exception cref="SearchUnavailableException">An item was answered 429 or 503: the index couldn't take it now.</exception>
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
      HttpStatusCode? unavailable = null;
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
          if (status is 429 or 503 && unavailable != HttpStatusCode.TooManyRequests)
          {
            unavailable = (HttpStatusCode)status;
          }

          if (failures.Count < MaxReportedFailures)
          {
            failures.Add(Describe(action.Name, status, action.Value));
          }
        }
      }

      if (failed > 0)
      {
        string message = "OpenSearch rejected " + failed + " of " + items.GetArrayLength() + " bulk items: " + string.Join("; ", failures);
        throw unavailable is { } statusCode
          ? new SearchUnavailableException(message, null, statusCode)
          : new HttpRequestException(message);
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

  private static string Line(object value) => JsonSerializer.Serialize(value) + "\n";

  // Serialized as {"_index":"…","_id":"…","routing":"…"}, without _index when the body is sent to an index's own _bulk.
  private sealed record BulkTarget(
    [property: System.Text.Json.Serialization.JsonPropertyName("_index"), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Index,
    [property: System.Text.Json.Serialization.JsonPropertyName("_id")] string Id,
    [property: System.Text.Json.Serialization.JsonPropertyName("routing")] string Routing);
}