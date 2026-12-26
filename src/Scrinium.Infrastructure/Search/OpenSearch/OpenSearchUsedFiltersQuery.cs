using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Builds and reads the request that tells which status, assignee and date values are set on any bundle the caller can see
/// (WORK-1): a <c>size: 0</c> search of the bundles' entries inside the access filter, with one <c>exists</c> count per field.
/// </summary>
public static class OpenSearchUsedFiltersQuery
{
  private static readonly string[] Fields =
  [
    OpenSearchFields.StatusField,
    OpenSearchFields.AssignedToField,
    OpenSearchFields.DocumentDateField,
    OpenSearchFields.DueDateField,
    OpenSearchFields.ExpiresDateField,
  ];

  /// <summary>Builds the <c>_search</c> body, or <c>null</c> when <paramref name="tokens"/> has no usable token.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  public static JsonObject? Build(IEnumerable<string> tokens)
  {
    ArgumentNullException.ThrowIfNull(tokens);
    if (OpenSearchSearchService.BuildTermsFilter(OpenSearchFields.AccessTokensField, tokens) is not JsonObject accessFilter)
    {
      return null;
    }

    JsonObject aggregations = new();
    foreach (string field in Fields)
    {
      aggregations[field] = new JsonObject { ["filter"] = new JsonObject { ["exists"] = new JsonObject { ["field"] = field } } };
    }

    return new JsonObject
    {
      ["size"] = 0,
      ["track_total_hits"] = false,
      ["query"] = new JsonObject
      {
        ["bool"] = new JsonObject { ["filter"] = new JsonArray(accessFilter, OpenSearchBundleQuery.KindFilter(OpenSearchFields.EntryKindBundle)) },
      },
      ["aggs"] = aggregations,
    };
  }

  /// <summary>Reads the answer; a missing count reads as not used.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
  /// <exception cref="JsonException"><paramref name="json"/> isn't JSON.</exception>
  public static UsedFilters Parse(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument document = JsonDocument.Parse(json))
    {
      document.RootElement.TryGetProperty("aggregations", out JsonElement aggregations);
      bool Used(string field) =>
        aggregations.ValueKind == JsonValueKind.Object
        && aggregations.TryGetProperty(field, out JsonElement filter)
        && filter.TryGetProperty("doc_count", out JsonElement count)
        && count.GetInt64() > 0;
      return new UsedFilters(
        Used(OpenSearchFields.StatusField),
        Used(OpenSearchFields.AssignedToField),
        Used(OpenSearchFields.DocumentDateField),
        Used(OpenSearchFields.DueDateField),
        Used(OpenSearchFields.ExpiresDateField));
    }
  }
}