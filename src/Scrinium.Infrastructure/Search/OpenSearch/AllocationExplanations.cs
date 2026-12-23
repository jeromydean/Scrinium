using System.Text.Json;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Turns OpenSearch's <c>_cluster/allocation/explain</c> answer for an unassigned shard into one plain sentence
/// (ADMIN-1). Known deciders get Scrinium's own words; anything else keeps OpenSearch's explanation.
/// </summary>
public static class AllocationExplanations
{
  /// <summary>The sentence for a replica that can't share its primary's node.</summary>
  public const string SameNode = "A replica can't be placed on the node that holds its primary. Add a data node or lower the replicas.";

  /// <summary>The sentence for a node whose disk is past the watermark.</summary>
  public const string DiskFull = "The nodes' disks are too full to take the shard. Free disk space or add a node.";

  /// <summary>The sentence for a shard that failed too often.</summary>
  public const string TooManyRetries = "Placing the shard failed too many times. Fix the cause, then retry with POST _cluster/reroute?retry_failed=true.";

  /// <summary>The sentence for a shard with no node that has a copy.</summary>
  public const string NoValidCopy = "No node holds a usable copy of this primary: its documents can't be searched until a rebuild.";

  /// <summary>The sentence when OpenSearch says nothing usable.</summary>
  public const string Unknown = "OpenSearch didn't say why.";

  /// <summary>Reads the answer and returns one sentence.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
  /// <exception cref="JsonException"><paramref name="json"/> isn't JSON.</exception>
  public static string Describe(string json)
  {
    ArgumentNullException.ThrowIfNull(json);
    using (JsonDocument doc = JsonDocument.Parse(json))
    {
      JsonElement root = doc.RootElement;
      HashSet<string> deciders = new(StringComparer.Ordinal);
      if (root.TryGetProperty("node_allocation_decisions", out JsonElement nodes) && nodes.ValueKind == JsonValueKind.Array)
      {
        foreach (JsonElement node in nodes.EnumerateArray())
        {
          if (node.TryGetProperty("deciders", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
          {
            foreach (JsonElement decider in list.EnumerateArray())
            {
              if (decider.TryGetProperty("decider", out JsonElement name) && name.GetString() is { } text)
              {
                deciders.Add(text);
              }
            }
          }
        }
      }

      if (deciders.Contains("same_shard"))
      {
        return SameNode;
      }

      if (deciders.Contains("disk_threshold"))
      {
        return DiskFull;
      }

      if (deciders.Contains("max_retry"))
      {
        return TooManyRetries;
      }

      string? reason = root.TryGetProperty("unassigned_info", out JsonElement info) && info.TryGetProperty("reason", out JsonElement r) ? r.GetString() : null;
      string? decision = root.TryGetProperty("can_allocate", out JsonElement can) ? can.GetString() : null;
      bool primary = root.TryGetProperty("primary", out JsonElement p) && p.ValueKind == JsonValueKind.True;
      if (decision == "no_valid_shard_copy" || (primary && reason == "NODE_LEFT"))
      {
        return NoValidCopy;
      }

      return root.TryGetProperty("allocate_explanation", out JsonElement explanation) && explanation.GetString() is { Length: > 0 } words
        ? words
        : Unknown;
    }
  }
}