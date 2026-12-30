using System.Globalization;
using Scrinium.Client.Api.Health;

namespace Scrinium.Client.Health;

/// <summary>The words and numbers of the Search index page (ADMIN-1).</summary>
public static class SearchIndexText
{
  /// <summary>What a rebuild is doing: "Waiting for the Worker", "Copying", "Switching over", ….</summary>
  public static string State(string state) => state switch
  {
    "requested" => "Waiting for the Worker",
    "building" => "Copying",
    "finishing" => "Switching over",
    "done" => "Done",
    "failed" => "Failed",
    _ => "Cancelled",
  };

  /// <summary><c>true</c> while a rebuild is waiting or running.</summary>
  public static bool IsActive(string state) => state is "requested" or "building" or "finishing";

  /// <summary>The mapping's state: "Up to date", "Rebuild needed" or "Not checked yet".</summary>
  public static string Mapping(string mapping) => mapping switch
  {
    "up-to-date" => "Up to date",
    "out-of-date" => "Rebuild needed",
    _ => "Not checked yet",
  };

  /// <summary>"1,204 sheets of 1,204 in the database".</summary>
  public static string Count(long indexed, long stored, string noun) =>
    string.Format(CultureInfo.InvariantCulture, "{0:N0} {2} of {1:N0} in the database", indexed, stored, noun);

  /// <summary>"1,000 of 1,204 sheets · 120 sheets/s".</summary>
  public static string Progress(SearchIndexRebuild rebuild)
  {
    ArgumentNullException.ThrowIfNull(rebuild);
    string text = string.Format(CultureInfo.InvariantCulture, "{0:N0} of {1:N0} sheets", rebuild.Done, rebuild.Total);
    return rebuild.RatePerSecond > 0
      ? text + string.Format(CultureInfo.InvariantCulture, " · {0:N0} sheets/s", rebuild.RatePerSecond)
      : text;
  }

  /// <summary>Progress from 0 to 100; 0 while the total is unknown.</summary>
  public static double Percent(SearchIndexRebuild rebuild)
  {
    ArgumentNullException.ThrowIfNull(rebuild);
    return rebuild.Total <= 0 ? 0 : Math.Clamp(100d * rebuild.Done / rebuild.Total, 0, 100);
  }

  /// <summary>The rebuild dialog's sentence: "It writes 310 bundles with 1,204 sheets."</summary>
  public static string WillWrite(long bundles, long sheets) =>
    string.Format(CultureInfo.InvariantCulture, "It writes {0:N0} bundles with {1:N0} sheets.", bundles, sheets);

  /// <summary>
  /// The hint when <paramref name="replicas"/> can't all be placed on <paramref name="dataNodes"/>, or <c>null</c>.
  /// </summary>
  public static string? ReplicaHint(int replicas, int dataNodes) =>
    dataNodes > 0 && replicas > dataNodes - 1
      ? string.Format(CultureInfo.InvariantCulture, "The cluster has {0} data node{1}: at most {2} replica{3} can be placed, so the index would stay yellow.", dataNodes, dataNodes == 1 ? string.Empty : "s", dataNodes - 1, dataNodes - 1 == 1 ? string.Empty : "s")
      : null;

  /// <summary>A node's disk: "45% used, 12.3 GB free".</summary>
  public static string Disk(SearchNodeInfo node)
  {
    ArgumentNullException.ThrowIfNull(node);
    long total = node.DiskUsedBytes + node.DiskFreeBytes;
    double percent = total <= 0 ? 0 : 100d * node.DiskUsedBytes / total;
    return string.Format(CultureInfo.InvariantCulture, "{0:0}% used, {1} free", percent, HealthText.Size(node.DiskFreeBytes));
  }

  /// <summary>A shard: "Shard 0 primary on node-1", or "Shard 1 replica not placed: …".</summary>
  public static string Shard(SearchShardInfo shard)
  {
    ArgumentNullException.ThrowIfNull(shard);
    string head = string.Format(CultureInfo.InvariantCulture, "Shard {0} {1}", shard.Shard, shard.Primary ? "primary" : "replica");
    if (shard.Node is null)
    {
      return head + " not placed" + (shard.UnassignedReason is null ? string.Empty : ": " + shard.UnassignedReason);
    }

    return shard.State == "STARTED" ? head + " on " + shard.Node : head + " " + shard.State.ToLowerInvariant() + " on " + shard.Node;
  }

  /// <summary>A rebuild's start in <paramref name="zone"/>: "23 Dec 14:02".</summary>
  public static string When(DateTime utc, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    return TimeZoneInfo.ConvertTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), zone).ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
  }

  /// <summary>The row of a past rebuild.</summary>
  public static RebuildRowItem Row(SearchIndexRebuild rebuild, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(rebuild);
    string? took = rebuild is { StartedAt: { } started, FinishedAt: { } finished } ? HealthText.For(finished - started) : null;
    return new RebuildRowItem(rebuild, When(rebuild.RequestedAt, zone), took);
  }
}