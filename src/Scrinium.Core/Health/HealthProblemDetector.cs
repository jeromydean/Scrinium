using System.Globalization;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;

namespace Scrinium.Core.Health;

/// <summary>
/// Finds what is wrong in a <see cref="HealthSnapshot"/> (ADMIN-1) and says it in plain words for an admin who
/// doesn't know Scrinium's insides: what it means for users, then what to do. Pure: the same snapshot, thresholds
/// and time give the same problems, worst first.
/// </summary>
public static class HealthProblemDetector
{
  /// <summary>The problems in <paramref name="snapshot"/>: critical before warning, then the oldest first.</summary>
  /// <param name="snapshot">What the health page knows.</param>
  /// <param name="thresholds">When something counts as a problem.</param>
  /// <param name="now">The current time (the API's clock).</param>
  /// <exception cref="ArgumentNullException"><paramref name="snapshot"/> or <paramref name="thresholds"/> is null.</exception>
  public static IReadOnlyList<HealthProblem> Detect(HealthSnapshot snapshot, HealthThresholds thresholds, DateTimeOffset now)
  {
    ArgumentNullException.ThrowIfNull(snapshot);
    ArgumentNullException.ThrowIfNull(thresholds);
    DateTime at = now.UtcDateTime;
    List<HealthProblem> problems = [];
    bool needsRebuild = NeedsRebuild(snapshot, problems);
    Instances(snapshot, problems);
    Dependencies(snapshot, problems);
    if (!needsRebuild)
    {
      IndexBehind(snapshot, thresholds, at, problems);
    }

    IndexMismatch(snapshot, problems);
    DeadLetters(snapshot, problems);
    Cluster(snapshot, problems);
    Disks(snapshot, problems);
    Jobs(snapshot, thresholds, problems);
    Drift(snapshot, thresholds, problems);
    RebuildFailed(snapshot, problems);
    return problems
      .OrderBy(p => p.Severity)
      .ThenBy(p => p.Since ?? DateTime.MaxValue)
      .ThenBy(p => p.Code, StringComparer.Ordinal)
      .ToList();
  }

  private static bool NeedsRebuild(HealthSnapshot snapshot, List<HealthProblem> problems)
  {
    InstanceHealth? reporter = snapshot.Instances
      .Where(i => i.Heartbeat.Service == ServiceKind.Worker && i.State != InstanceState.Stopped)
      .OrderByDescending(i => i.Heartbeat.LastSeenAt)
      .FirstOrDefault(i => i.Checks.Any(c => c.Name == DependencyCheckNames.IndexMapping));
    CheckedDependency? mapping = reporter?.Checks.First(c => c.Name == DependencyCheckNames.IndexMapping);
    if (reporter is null || mapping?.Status != CheckStatus.Unhealthy)
    {
      return false;
    }

    bool rebuilding = snapshot.Search?.ActiveRebuild is not null;
    problems.Add(new HealthProblem(
      HealthProblemCodes.IndexNeedsRebuild,
      HealthProblemSeverity.Critical,
      "The search index needs a rebuild",
      "This version of Scrinium stores search fields differently from the current index, so new and changed documents don't show up in search until the index is rebuilt. "
        + Sentence(mapping.Description)
        + (rebuilding ? "A rebuild is running; changes appear when it finishes." : "Start a rebuild: search keeps working meanwhile, and changes made in between are kept."),
      rebuilding ? HealthProblemAction.OpenSearchIndex : HealthProblemAction.StartRebuild,
      reporter.Heartbeat.LastSeenAt));
    return true;
  }

  private static void Instances(HealthSnapshot snapshot, List<HealthProblem> problems)
  {
    foreach ((ServiceKind service, string impact) in new[]
    {
      (ServiceKind.Worker, "Search won't show new or changed documents, and search index rebuilds won't run."),
      (ServiceKind.Processing, "Uploads won't be processed: they wait as \"in progress\" and their pages can't be searched or opened."),
    })
    {
      if (!snapshot.LiveInstances.Any(i => i.Heartbeat.Service == service))
      {
        DateTime? lastSeen = snapshot.Instances.Where(i => i.Heartbeat.Service == service).Select(i => (DateTime?)i.Heartbeat.LastSeenAt).Max();
        problems.Add(new HealthProblem(
          HealthProblemCodes.NoInstance,
          HealthProblemSeverity.Critical,
          service == ServiceKind.Worker ? "No Worker is running" : "No processing worker is running",
          impact + " Start the " + ServiceName(service) + (lastSeen is null ? "; none has reported since the system was set up." : "; the last one reported at " + Time(lastSeen.Value) + "."),
          HealthProblemAction.OpenServices,
          lastSeen));
      }
    }

    foreach (InstanceHealth silent in snapshot.Instances.Where(i => i.State == InstanceState.Silent))
    {
      ServiceHeartbeat h = silent.Heartbeat;
      bool last = !snapshot.LiveInstances.Any(i => i.Heartbeat.Service == h.Service);
      problems.Add(new HealthProblem(
        HealthProblemCodes.InstanceSilent,
        last ? HealthProblemSeverity.Critical : HealthProblemSeverity.Warning,
        "The " + ServiceName(h.Service) + " on " + h.Host + " stopped reporting",
        "It last reported at " + Time(h.LastSeenAt) + " and didn't say it was stopping, so it may have crashed or lost its connection to the database. "
          + (last ? "It was the last one running. " : "Others are still running, so work continues. ")
          + "Check the process on " + h.Host + " and its log.",
        HealthProblemAction.OpenServices,
        h.LastSeenAt));
    }
  }

  private static void Dependencies(HealthSnapshot snapshot, List<HealthProblem> problems)
  {
    IndexHealth? cluster = snapshot.Search?.Cluster?.Health;
    List<(string Who, CheckedDependency Check, DateTime At)> seen = snapshot.ApiChecks
      .Select(c => ("the API", c, snapshot.CheckedAt))
      .Concat(snapshot.LiveInstances
        .Where(i => i.Heartbeat.Service != ServiceKind.Api)
        .SelectMany(i => i.Checks.Select(c => (ServiceName(i.Heartbeat.Service) + " on " + i.Heartbeat.Host, c, i.Heartbeat.LastSeenAt))))
      .Where(s => s.c.Status != CheckStatus.Healthy && s.c.Name != DependencyCheckNames.IndexMapping)
      // A yellow or red cluster has its own problem.
      .Where(s => !(s.c.Name == DependencyCheckNames.OpenSearch && cluster is IndexHealth.Yellow or IndexHealth.Red))
      .ToList();

    foreach (IGrouping<string, (string Who, CheckedDependency Check, DateTime At)> byName in seen.GroupBy(s => s.Check.Name, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
    {
      List<(string Who, CheckedDependency Check, DateTime At)> down = byName.Where(s => s.Check.Status == CheckStatus.Unhealthy).ToList();
      List<(string Who, CheckedDependency Check, DateTime At)> evidence = down.Count > 0 ? down : byName.ToList();
      string who = string.Join(", ", evidence.Select(e => e.Who).Distinct(StringComparer.Ordinal));
      string description = Sentence(evidence[0].Check.Description);
      problems.Add(down.Count > 0
        ? new HealthProblem(
          HealthProblemCodes.DependencyDown,
          HealthProblemSeverity.Critical,
          byName.Key + " doesn't answer",
          DependencyImpact(byName.Key) + " Seen by " + who + ". " + description + "Check that " + byName.Key + " is running and reachable from there.",
          HealthProblemAction.OpenServices,
          evidence.Min(e => e.At))
        : new HealthProblem(
          HealthProblemCodes.DependencySlow,
          HealthProblemSeverity.Warning,
          byName.Key + " is slow or not fully healthy",
          "It answers, but slowly or with a warning, so work that needs it is slower. Seen by " + who + ". " + description + "Check its load and resources.",
          HealthProblemAction.OpenServices,
          evidence.Min(e => e.At)));
    }
  }

  private static void IndexBehind(HealthSnapshot snapshot, HealthThresholds thresholds, DateTime now, List<HealthProblem> problems)
  {
    OutboxConsumerStatus? indexer = snapshot.Outbox.FirstOrDefault(c => c.Consumer == OutboxSubscriptions.SearchIndexer);
    if (indexer?.OldestPendingAt is not { } oldest)
    {
      return;
    }

    TimeSpan age = now - oldest;
    if (age <= thresholds.IndexBehindWarning)
    {
      return;
    }

    bool critical = age > thresholds.IndexBehindCritical;
    problems.Add(new HealthProblem(
      HealthProblemCodes.IndexBehind,
      critical ? HealthProblemSeverity.Critical : HealthProblemSeverity.Warning,
      "Search is " + Duration(age) + " behind",
      Count(indexer.Pending, "change") + " to documents wait to reach the search index; the oldest has waited " + Duration(age)
        + ". Until then search shows the old state. Check that the Worker is running and that OpenSearch answers.",
      HealthProblemAction.OpenServices,
      oldest));
  }

  private static void IndexMismatch(HealthSnapshot snapshot, List<HealthProblem> problems)
  {
    if (snapshot.Search is not { Live: { } live } search || search.ActiveRebuild is not null)
    {
      return;
    }

    OutboxConsumerStatus? indexer = snapshot.Outbox.FirstOrDefault(c => c.Consumer == OutboxSubscriptions.SearchIndexer);
    if (indexer is { Pending: > 0 })
    {
      return;
    }

    bool sheetsDiffer = live.Sheets != search.StoredSheets;
    bool bundlesDiffer = search.StoredBundles <= SearchHealth.ExactBundleCountUpTo && live.Bundles != search.StoredBundles;
    if (!sheetsDiffer && !bundlesDiffer)
    {
      return;
    }

    problems.Add(new HealthProblem(
      HealthProblemCodes.IndexMismatch,
      HealthProblemSeverity.Warning,
      "The search index doesn't match the documents",
      "Nothing is waiting to be indexed, yet the index holds " + Count(live.Sheets, "page") + " in " + Count(live.Bundles, "document")
        + " while the database has " + Count(search.StoredSheets, "page") + " in " + Count(search.StoredBundles, "document")
        + ". Search may miss documents or show deleted ones. A rebuild fixes it.",
      HealthProblemAction.OpenSearchIndex,
      snapshot.CheckedAt));
  }

  private static void DeadLetters(HealthSnapshot snapshot, List<HealthProblem> problems)
  {
    int dead = snapshot.Outbox.Sum(c => c.Dead);
    if (dead == 0)
    {
      return;
    }

    DateTime? first = snapshot.DeadLetterGroups.Count == 0 ? null : snapshot.DeadLetterGroups.Min(g => g.FirstSeen);
    int reasons = snapshot.DeadLetterGroups.Count;
    problems.Add(new HealthProblem(
      HealthProblemCodes.DeadLetters,
      HealthProblemSeverity.Warning,
      Count(dead, "change") + " failed for good",
      "These changes failed too often and are no longer tried, so search may show an old state of some documents"
        + (reasons > 0 ? " (" + Count(reasons, "reason") + ")" : string.Empty)
        + ". Fix the cause shown with each group, then retry them.",
      HealthProblemAction.RetryDeadLetters,
      first));
  }

  private static void Cluster(HealthSnapshot snapshot, List<HealthProblem> problems)
  {
    if (snapshot.Search?.Cluster is not { } cluster || cluster.Health == IndexHealth.Green)
    {
      return;
    }

    int unassigned = cluster.Shards.Count(s => s.Node is null);
    bool singleNodeWithReplicas = cluster.DataNodes == 1 && snapshot.Search.Replicas > 0;
    if (cluster.Health == IndexHealth.Yellow)
    {
      problems.Add(new HealthProblem(
        HealthProblemCodes.ClusterYellow,
        HealthProblemSeverity.Warning,
        "The search cluster is yellow",
        "Search works, but " + (unassigned > 0 ? Count(unassigned, "copy", "copies") + " of the index can't be placed" : "some copies of the index can't be placed")
          + ", so losing a node could lose search data. "
          + (singleNodeWithReplicas
            ? "The cluster has one node, so replicas can never be placed: set the index's replicas to 0."
            : "Check the cluster's nodes and the reasons shown for unassigned shards."),
        HealthProblemAction.OpenSearchIndex,
        snapshot.CheckedAt));
      return;
    }

    problems.Add(new HealthProblem(
      HealthProblemCodes.ClusterRed,
      HealthProblemSeverity.Critical,
      "The search cluster is red",
      "Part of the index has no copy on any node, so search misses documents and changes to them fail. Check the cluster's nodes and the reasons shown for unassigned shards.",
      HealthProblemAction.OpenSearchIndex,
      snapshot.CheckedAt));
  }

  private static void Disks(HealthSnapshot snapshot, List<HealthProblem> problems)
  {
    if (snapshot.Search?.Cluster is not { } cluster)
    {
      return;
    }

    DiskWatermarks marks = snapshot.Search.Watermarks ?? DiskWatermarks.Default;
    foreach (SearchNode node in cluster.Nodes.Where(n => n.IsDataNode))
    {
      DiskLevel level = marks.LevelOf(node.DiskUsedBytes, node.DiskFreeBytes);
      if (level == DiskLevel.Fine)
      {
        continue;
      }

      string used = UsedPercent(node).ToString("0", CultureInfo.InvariantCulture) + "% used, " + Bytes.Format(node.DiskFreeBytes) + " free";
      string impact = level switch
      {
        DiskLevel.FloodStage => "Above " + marks.FloodStage + " OpenSearch makes its indexes read-only, so changes no longer reach search.",
        DiskLevel.High => "Above " + marks.High + " OpenSearch moves shards away from it, and at " + marks.FloodStage + " search stops taking changes.",
        _ => "Above " + marks.Low + " OpenSearch puts no new shards on it; at " + marks.High + " it starts moving them away.",
      };
      problems.Add(new HealthProblem(
        HealthProblemCodes.DiskWatermark,
        level == DiskLevel.Low ? HealthProblemSeverity.Warning : HealthProblemSeverity.Critical,
        "Search node " + node.Name + " is running out of disk",
        "Its disk is " + used + ". " + impact + " Free disk space or add a node.",
        HealthProblemAction.OpenSearchIndex,
        snapshot.CheckedAt));
    }
  }

  private static void Jobs(HealthSnapshot snapshot, HealthThresholds thresholds, List<HealthProblem> problems)
  {
    ProcessingBacklog queue = snapshot.Processing;
    if (queue.Stuck.Count > 0)
    {
      problems.Add(new HealthProblem(
        HealthProblemCodes.JobsStuck,
        HealthProblemSeverity.Warning,
        Count(queue.Stuck.Count, "upload") + " not moving",
        "They have waited over " + Duration(thresholds.JobWaitWarning) + " to be picked up, or a processing worker stopped answering while working on them "
          + Count(thresholds.LeaseLossesStuck, "time") + " or more. Their pages can't be searched yet. Check that processing workers are running and have enough memory; a file that crashes them keeps doing so.",
        HealthProblemAction.OpenProcessing,
        queue.Stuck.Min(s => s.StuckSince)));
    }

    if (queue.FailedLastHour > thresholds.FailureSpikeCount
      && queue.FailedLastHour > queue.UploadsLastHour * thresholds.FailureSpikeShare)
    {
      problems.Add(new HealthProblem(
        HealthProblemCodes.FailureSpike,
        HealthProblemSeverity.Warning,
        "Many uploads are failing",
        queue.FailedLastHour.ToString(CultureInfo.InvariantCulture) + " of the " + Count(queue.UploadsLastHour, "upload") + " of the last hour failed. "
          + "Often a service the processing needs (Tika, Gotenberg, storage) has a problem; see the failures by reason.",
        HealthProblemAction.OpenProcessing,
        queue.FirstFailureLastHour));
    }
  }

  private static void Drift(HealthSnapshot snapshot, HealthThresholds thresholds, List<HealthProblem> problems)
  {
    List<InstanceHealth> live = snapshot.LiveInstances.ToList();
    List<IGrouping<string, InstanceHealth>> versions = live.GroupBy(i => i.Heartbeat.Version, StringComparer.Ordinal).ToList();
    if (versions.Count > 1)
    {
      problems.Add(new HealthProblem(
        HealthProblemCodes.VersionDrift,
        HealthProblemSeverity.Warning,
        "Processes run different versions",
        "Running: " + string.Join("; ", versions.OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + " (" + string.Join(", ", g.Select(Who)) + ")"))
          + ". Mixed versions can disagree about data. Finish the update so every process runs the same version.",
        HealthProblemAction.OpenServices,
        live.Max(i => i.Heartbeat.StartedAt)));
    }

    if (snapshot.LatestAppliedMigration is { Length: > 0 } applied)
    {
      List<InstanceHealth> mismatched = live
        .Where(i => i.Heartbeat.MigrationId is { Length: > 0 } known && !string.Equals(known, applied, StringComparison.Ordinal))
        .ToList();
      if (mismatched.Count > 0)
      {
        problems.Add(new HealthProblem(
          HealthProblemCodes.MigrationMismatch,
          HealthProblemSeverity.Critical,
          "A process doesn't match the database",
          string.Join(", ", mismatched.Select(Who)) + " " + (mismatched.Count == 1 ? "was" : "were") + " built for a different database version than the one in use (" + applied + "). "
            + "It may read or write data wrongly. Update the process, or apply the database migrations, so they match.",
          HealthProblemAction.OpenServices,
          mismatched.Min(i => i.Heartbeat.StartedAt)));
      }
    }

    List<InstanceHealth> skewed = live.Where(i => (i.Heartbeat.ReportedAt - i.Heartbeat.LastSeenAt).Duration() > thresholds.ClockSkew).ToList();
    if (skewed.Count > 0)
    {
      problems.Add(new HealthProblem(
        HealthProblemCodes.ClockSkew,
        HealthProblemSeverity.Warning,
        "A server's clock is off",
        string.Join(", ", skewed.Select(i => Who(i) + " (" + Duration((i.Heartbeat.ReportedAt - i.Heartbeat.LastSeenAt).Duration()) + ")"))
          + " differs from the database's clock by more than " + Duration(thresholds.ClockSkew)
          + ". Times shown to users may be wrong, and above 30 s sign-ins start failing. Turn on time synchronization (NTP) there.",
        HealthProblemAction.OpenServices,
        skewed.Min(i => i.Heartbeat.LastSeenAt)));
    }
  }

  private static void RebuildFailed(HealthSnapshot snapshot, List<HealthProblem> problems)
  {
    if (snapshot.Search is not { ActiveRebuild: null, LatestRebuild: { State: SearchIndexRebuildState.Failed } failed })
    {
      return;
    }

    problems.Add(new HealthProblem(
      HealthProblemCodes.RebuildFailed,
      HealthProblemSeverity.Warning,
      "The last search index rebuild failed",
      "Search still uses the index from before, so nothing was lost. " + Sentence(failed.LastError) + "Fix the cause and start the rebuild again.",
      HealthProblemAction.OpenSearchIndex,
      failed.FinishedAt ?? failed.RequestedAt));
  }

  private static string DependencyImpact(string name) => name switch
  {
    DependencyCheckNames.PostgreSql => "Nothing works without the database: sign-in, search, uploads and viewing fail.",
    DependencyCheckNames.OpenSearch => "Search fails, and changes to documents wait until it is back.",
    DependencyCheckNames.BlobStorage => "Files can't be stored or read: uploads fail and pages don't open.",
    DependencyCheckNames.Tika => "Uploads can't be read for their text and details, so processing waits and then fails.",
    DependencyCheckNames.Gotenberg => "Office and text files can't be turned into pages, so their uploads fail.",
    DependencyCheckNames.OutboxListener => "The Worker notices new changes only every few seconds instead of at once.",
    _ when name.StartsWith(DependencyCheckNames.IdentityProviderPrefix, StringComparison.Ordinal) => "People who sign in through it can't sign in.",
    _ => "Work that needs it fails.",
  };

  private static string ServiceName(ServiceKind service) => service switch
  {
    ServiceKind.Api => "API",
    ServiceKind.Worker => "Worker",
    _ => "processing worker",
  };

  private static string Who(InstanceHealth instance) => ServiceName(instance.Heartbeat.Service) + " on " + instance.Heartbeat.Host;

  private static double UsedPercent(SearchNode node)
  {
    long total = node.DiskUsedBytes + node.DiskFreeBytes;
    return total == 0 ? 0 : node.DiskUsedBytes * 100.0 / total;
  }

  private static string Sentence(string? text)
  {
    if (string.IsNullOrWhiteSpace(text))
    {
      return string.Empty;
    }

    string trimmed = text.Trim();
    return trimmed.EndsWith('.') || trimmed.EndsWith('!') || trimmed.EndsWith('?') ? trimmed + " " : trimmed + ". ";
  }

  private static string Count(long count, string singular, string? plural = null) =>
    count.ToString("N0", CultureInfo.InvariantCulture) + " " + (count == 1 ? singular : plural ?? singular + "s");

  private static string Time(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";

  /// <summary>"45 s", "12 min", "3 h 5 min" or "2 days".</summary>
  private static string Duration(TimeSpan span)
  {
    if (span < TimeSpan.FromMinutes(1))
    {
      return Math.Max(0, (int)span.TotalSeconds).ToString(CultureInfo.InvariantCulture) + " s";
    }

    if (span < TimeSpan.FromHours(1))
    {
      return ((int)span.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min";
    }

    if (span < TimeSpan.FromDays(2))
    {
      return ((int)span.TotalHours).ToString(CultureInfo.InvariantCulture) + " h" + (span.Minutes > 0 ? " " + span.Minutes.ToString(CultureInfo.InvariantCulture) + " min" : string.Empty);
    }

    return ((int)span.TotalDays).ToString(CultureInfo.InvariantCulture) + " days";
  }
}