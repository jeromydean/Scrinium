using Scrinium.Core.Health;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

// ADMIN-1 slice 3: every problem code at and just past its threshold, the order, Since, and an all-clear snapshot.
public sealed class HealthProblemDetectorTests
{
  private const string Migration = "20261223123519_SearchIndexRebuilds";
  private const long Gb = 1L << 30;
  private static readonly DateTime Now = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);
  private static readonly HealthThresholds Thresholds = new();

  [Fact]
  public void Detect_AllClear_ReportsNothing()
  {
    Assert.Empty(Detect(Healthy()));
  }

  [Theory]
  [InlineData(ServiceKind.Worker)]
  [InlineData(ServiceKind.Processing)]
  public void Detect_NoLiveInstanceOfAService_NoInstanceCritical(ServiceKind service)
  {
    HealthSnapshot snapshot = Healthy() with { Instances = [.. Healthy().Instances.Where(i => i.Heartbeat.Service != service)] };

    HealthProblem problem = Single(snapshot, HealthProblemCodes.NoInstance);

    Assert.Equal((HealthProblemSeverity.Critical, HealthProblemAction.OpenServices, (DateTime?)null), (problem.Severity, problem.Action, problem.Since));

    // Its rows may have been removed or pruned, so it can't claim that none ever ran (ADMIN-7).
    Assert.EndsWith("none has reported recently.", problem.Explanation, StringComparison.Ordinal);
  }

  [Fact]
  public void Detect_OnlyAStoppedWorker_NoInstanceSinceItsLastHeartbeat()
  {
    InstanceHealth stopped = Instance(ServiceKind.Worker, "w", state: InstanceState.Stopped, lastSeen: Now.AddHours(-2));
    HealthSnapshot snapshot = Healthy() with { Instances = [Instance(ServiceKind.Processing, "p"), stopped] };

    Assert.Equal(Now.AddHours(-2), Single(snapshot, HealthProblemCodes.NoInstance).Since);
  }

  [Fact]
  public void Detect_SilentInstanceWithAnotherLive_InstanceSilentWarningSinceItsLastHeartbeat()
  {
    InstanceHealth silent = Instance(ServiceKind.Processing, "p2", state: InstanceState.Silent, lastSeen: Now.AddMinutes(-3));
    HealthSnapshot snapshot = Healthy() with { Instances = [.. Healthy().Instances, silent] };

    HealthProblem problem = Single(snapshot, HealthProblemCodes.InstanceSilent);

    Assert.Equal((HealthProblemSeverity.Warning, (DateTime?)Now.AddMinutes(-3)), (problem.Severity, problem.Since));
  }

  [Fact]
  public void Detect_SilentLastInstance_InstanceSilentCritical()
  {
    InstanceHealth silent = Instance(ServiceKind.Processing, "p", state: InstanceState.Silent, lastSeen: Now.AddMinutes(-3));
    HealthSnapshot snapshot = Healthy() with { Instances = [Instance(ServiceKind.Worker, "w"), silent] };

    Assert.Equal(HealthProblemSeverity.Critical, Single(snapshot, HealthProblemCodes.InstanceSilent).Severity);
  }

  [Fact]
  public void Detect_UnhealthyCheckSeenByTwo_OneDependencyDownNamingBoth()
  {
    CheckedDependency down = Check(DependencyCheckNames.BlobStorage, CheckStatus.Unhealthy, "Connection refused");
    HealthSnapshot snapshot = Healthy() with
    {
      ApiChecks = [down],
      Instances = [Instance(ServiceKind.Worker, "w"), Instance(ServiceKind.Processing, "p", checks: [down])],
    };

    HealthProblem problem = Single(snapshot, HealthProblemCodes.DependencyDown);

    Assert.Equal(HealthProblemSeverity.Critical, problem.Severity);
    Assert.Contains("the API", problem.Explanation, StringComparison.Ordinal);
    Assert.Contains("processing worker on host-p", problem.Explanation, StringComparison.Ordinal);
    Assert.Contains("Connection refused.", problem.Explanation, StringComparison.Ordinal);
  }

  [Fact]
  public void Detect_DegradedCheck_DependencySlowWarning()
  {
    HealthSnapshot snapshot = Healthy() with { ApiChecks = [Check(DependencyCheckNames.PostgreSql, CheckStatus.Degraded, "Slow")] };

    Assert.Equal(HealthProblemSeverity.Warning, Single(snapshot, HealthProblemCodes.DependencySlow).Severity);
  }

  [Fact]
  public void Detect_SilentInstancesChecks_AreIgnored()
  {
    InstanceHealth silent = Instance(ServiceKind.Processing, "p2", state: InstanceState.Silent, checks: [Check(DependencyCheckNames.Tika, CheckStatus.Unhealthy, "x")]);
    HealthSnapshot snapshot = Healthy() with { Instances = [.. Healthy().Instances, silent] };

    Assert.DoesNotContain(Detect(snapshot), p => p.Code == HealthProblemCodes.DependencyDown);
  }

  [Fact]
  public void Detect_MappingOutOfDate_IndexNeedsRebuildWithStartRebuildAndNoDependencyDown()
  {
    InstanceHealth worker = Instance(ServiceKind.Worker, "w", checks: [Check(DependencyCheckNames.IndexMapping, CheckStatus.Unhealthy, "Field 'x' changed")]);
    HealthSnapshot snapshot = Healthy() with
    {
      Instances = [worker, Instance(ServiceKind.Processing, "p")],
      Outbox = [Indexer(pending: 3, oldest: Now.AddHours(-2))],
    };

    IReadOnlyList<HealthProblem> problems = Detect(snapshot);

    HealthProblem problem = Assert.Single(problems, p => p.Code == HealthProblemCodes.IndexNeedsRebuild);
    Assert.Equal((HealthProblemSeverity.Critical, HealthProblemAction.StartRebuild), (problem.Severity, problem.Action));
    Assert.DoesNotContain(problems, p => p.Code is HealthProblemCodes.DependencyDown or HealthProblemCodes.IndexBehind);
  }

  [Fact]
  public void Detect_MappingOutOfDateWhileRebuilding_OffersTheSearchIndexPage()
  {
    InstanceHealth worker = Instance(ServiceKind.Worker, "w", checks: [Check(DependencyCheckNames.IndexMapping, CheckStatus.Unhealthy, "x")]);
    HealthSnapshot snapshot = Healthy() with
    {
      Instances = [worker, Instance(ServiceKind.Processing, "p")],
      Search = HealthySearch() with { ActiveRebuild = Rebuild() },
    };

    Assert.Equal(HealthProblemAction.OpenSearchIndex, Single(snapshot, HealthProblemCodes.IndexNeedsRebuild).Action);
  }

  [Theory]
  [InlineData(5 * 60, null)]
  [InlineData(5 * 60 + 1, HealthProblemSeverity.Warning)]
  [InlineData(30 * 60, HealthProblemSeverity.Warning)]
  [InlineData(30 * 60 + 1, HealthProblemSeverity.Critical)]
  public void Detect_OldestPendingChange_IndexBehindByAge(int ageSeconds, HealthProblemSeverity? expected)
  {
    DateTime oldest = Now.AddSeconds(-ageSeconds);
    HealthSnapshot snapshot = Healthy() with { Outbox = [Indexer(pending: 4, oldest: oldest)] };

    HealthProblem? problem = Detect(snapshot).SingleOrDefault(p => p.Code == HealthProblemCodes.IndexBehind);

    Assert.Equal(expected, problem?.Severity);
    if (problem is not null)
    {
      Assert.Equal(oldest, problem.Since);
    }
  }

  [Fact]
  public void Detect_CountsDifferWithNothingPending_IndexMismatchWarning()
  {
    HealthSnapshot snapshot = Healthy() with { Search = HealthySearch() with { Live = new SearchIndexStats(9, 2, 100) } };

    HealthProblem problem = Single(snapshot, HealthProblemCodes.IndexMismatch);

    Assert.Equal((HealthProblemSeverity.Warning, HealthProblemAction.OpenSearchIndex), (problem.Severity, problem.Action));
  }

  [Fact]
  public void Detect_CountsDifferWhilePendingOrRebuilding_NoMismatch()
  {
    HealthSnapshot pending = Healthy() with { Search = HealthySearch() with { Live = new SearchIndexStats(9, 2, 100) }, Outbox = [Indexer(pending: 1, oldest: Now)] };
    HealthSnapshot rebuilding = Healthy() with { Search = HealthySearch() with { Live = new SearchIndexStats(9, 2, 100), ActiveRebuild = Rebuild() } };

    Assert.DoesNotContain(Detect(pending), p => p.Code == HealthProblemCodes.IndexMismatch);
    Assert.DoesNotContain(Detect(rebuilding), p => p.Code == HealthProblemCodes.IndexMismatch);
  }

  [Fact]
  public void Detect_BundleCountsDifferAboveTheExactLimit_NoMismatch()
  {
    long many = SearchHealth.ExactBundleCountUpTo + 1;
    HealthSnapshot snapshot = Healthy() with { Search = HealthySearch() with { Live = new SearchIndexStats(10, many - 7, 100), StoredBundles = many } };

    Assert.DoesNotContain(Detect(snapshot), p => p.Code == HealthProblemCodes.IndexMismatch);
  }

  [Theory]
  [InlineData(0, false)]
  [InlineData(1, true)]
  public void Detect_DeadDeliveries_DeadLettersWithRetrySinceTheOldest(int dead, bool expected)
  {
    HealthSnapshot snapshot = Healthy() with
    {
      Outbox = [new OutboxConsumerStatus(OutboxSubscriptions.SearchIndexer, 0, dead, null, 0)],
      DeadLetterGroups = dead == 0 ? [] : [new DeadLetterGroup("k", "s", dead, Now.AddDays(-1), Now, ["SheetIndexed"])],
    };

    HealthProblem? problem = Detect(snapshot).SingleOrDefault(p => p.Code == HealthProblemCodes.DeadLetters);

    Assert.Equal(expected, problem is not null);
    if (problem is not null)
    {
      Assert.Equal((HealthProblemAction.RetryDeadLetters, (DateTime?)Now.AddDays(-1)), (problem.Action, problem.Since));
    }
  }

  [Fact]
  public void Detect_YellowSingleNodeWithReplicas_TellsToSetReplicasToZero()
  {
    HealthSnapshot snapshot = Healthy() with { Search = HealthySearch() with { Replicas = 1, Cluster = Cluster(IndexHealth.Yellow) } };

    HealthProblem problem = Single(snapshot, HealthProblemCodes.ClusterYellow);

    Assert.Equal(HealthProblemSeverity.Warning, problem.Severity);
    Assert.Contains("set the index's replicas to 0", problem.Explanation, StringComparison.Ordinal);
  }

  [Fact]
  public void Detect_RedCluster_ClusterRedCriticalAndNoOpenSearchDependencyProblem()
  {
    HealthSnapshot snapshot = Healthy() with
    {
      ApiChecks = [Check(DependencyCheckNames.OpenSearch, CheckStatus.Unhealthy, "Cluster is red")],
      Search = HealthySearch() with { Cluster = Cluster(IndexHealth.Red) },
    };

    IReadOnlyList<HealthProblem> problems = Detect(snapshot);

    Assert.Equal(HealthProblemSeverity.Critical, Assert.Single(problems, p => p.Code == HealthProblemCodes.ClusterRed).Severity);
    Assert.DoesNotContain(problems, p => p.Code == HealthProblemCodes.DependencyDown);
  }

  [Theory]
  [InlineData(84, null)]
  [InlineData(85, HealthProblemSeverity.Warning)]
  [InlineData(90, HealthProblemSeverity.Critical)]
  public void Detect_NodeDisk_DiskWatermarkByLevel(long usedPercent, HealthProblemSeverity? expected)
  {
    HealthSnapshot snapshot = Healthy() with { Search = HealthySearch() with { Cluster = Cluster(IndexHealth.Green, usedPercent) } };

    Assert.Equal(expected, Detect(snapshot).SingleOrDefault(p => p.Code == HealthProblemCodes.DiskWatermark)?.Severity);
  }

  [Fact]
  public void Detect_StuckJob_JobsStuckSinceTheEarliest()
  {
    StuckJob first = new(Identity.FromGuid(Guid.NewGuid()), IngestionStage.Ocr, 2, null, 0, Now.AddHours(-3));
    StuckJob second = new(Identity.FromGuid(Guid.NewGuid()), IngestionStage.Split, 0, Now.AddHours(-1), 0, Now.AddHours(-1));
    HealthSnapshot snapshot = Healthy() with { Processing = ProcessingBacklog.Empty with { Stuck = [first, second] } };

    HealthProblem problem = Single(snapshot, HealthProblemCodes.JobsStuck);

    Assert.Equal((HealthProblemAction.OpenProcessing, (DateTime?)Now.AddHours(-3)), (problem.Action, problem.Since));
  }

  [Theory]
  [InlineData(10, 20, false)]
  [InlineData(11, 54, true)]
  [InlineData(11, 55, false)]
  public void Detect_FailedUploads_FailureSpikeOverCountAndShare(int failed, int uploads, bool expected)
  {
    HealthSnapshot snapshot = Healthy() with { Processing = ProcessingBacklog.Empty with { FailedLastHour = failed, UploadsLastHour = uploads, FirstFailureLastHour = Now.AddMinutes(-40) } };

    Assert.Equal(expected, Detect(snapshot).Any(p => p.Code == HealthProblemCodes.FailureSpike));
  }

  [Fact]
  public void Detect_LiveInstancesOnTwoVersions_VersionDrift()
  {
    HealthSnapshot snapshot = Healthy() with { Instances = [Instance(ServiceKind.Worker, "w"), Instance(ServiceKind.Processing, "p", version: "2.0")] };

    Assert.Equal(HealthProblemSeverity.Warning, Single(snapshot, HealthProblemCodes.VersionDrift).Severity);
  }

  [Fact]
  public void Detect_StoppedInstanceOnAnotherVersion_NoDrift()
  {
    HealthSnapshot snapshot = Healthy() with { Instances = [.. Healthy().Instances, Instance(ServiceKind.Worker, "old", version: "0.9", state: InstanceState.Stopped)] };

    Assert.DoesNotContain(Detect(snapshot), p => p.Code == HealthProblemCodes.VersionDrift);
  }

  [Fact]
  public void Detect_InstanceBuiltForAnotherMigration_MigrationMismatchCritical()
  {
    HealthSnapshot snapshot = Healthy() with { Instances = [Instance(ServiceKind.Worker, "w"), Instance(ServiceKind.Processing, "p", migration: "20261201000000_Old")] };

    Assert.Equal(HealthProblemSeverity.Critical, Single(snapshot, HealthProblemCodes.MigrationMismatch).Severity);
  }

  [Fact]
  public void Detect_NoAppliedMigrationKnown_NoMismatch()
  {
    HealthSnapshot snapshot = Healthy() with { LatestAppliedMigration = null, Instances = [Instance(ServiceKind.Worker, "w", migration: "x"), Instance(ServiceKind.Processing, "p")] };

    Assert.DoesNotContain(Detect(snapshot), p => p.Code == HealthProblemCodes.MigrationMismatch);
  }

  [Theory]
  [InlineData(10, false)]
  [InlineData(11, true)]
  [InlineData(-11, true)]
  public void Detect_ClockOff_ClockSkewJustPastTheThreshold(int skewSeconds, bool expected)
  {
    HealthSnapshot snapshot = Healthy() with { Instances = [Instance(ServiceKind.Worker, "w", skew: TimeSpan.FromSeconds(skewSeconds)), Instance(ServiceKind.Processing, "p")] };

    Assert.Equal(expected, Detect(snapshot).Any(p => p.Code == HealthProblemCodes.ClockSkew));
  }

  [Fact]
  public void Detect_LatestRebuildFailed_RebuildFailedSinceItEnded()
  {
    SearchIndexRebuild failed = Rebuild();
    failed.Claim("w", Now);
    failed.Finish(SearchIndexRebuildState.Failed, "Disk full", Now.AddMinutes(-10));
    HealthSnapshot snapshot = Healthy() with { Search = HealthySearch() with { LatestRebuild = failed } };

    HealthProblem problem = Single(snapshot, HealthProblemCodes.RebuildFailed);

    Assert.Equal((HealthProblemAction.OpenSearchIndex, (DateTime?)Now.AddMinutes(-10)), (problem.Action, problem.Since));
    Assert.Contains("Disk full.", problem.Explanation, StringComparison.Ordinal);
  }

  [Fact]
  public void Detect_SeveralProblems_CriticalFirstThenOldest()
  {
    HealthSnapshot snapshot = Healthy() with
    {
      Instances = [Instance(ServiceKind.Worker, "w")],
      Outbox = [new OutboxConsumerStatus(OutboxSubscriptions.SearchIndexer, 0, 2, null, 0)],
      DeadLetterGroups = [new DeadLetterGroup("k", "s", 2, Now.AddDays(-2), Now, ["SheetIndexed"])],
      Processing = ProcessingBacklog.Empty with { Stuck = [new StuckJob(Identity.FromGuid(Guid.NewGuid()), IngestionStage.Ocr, 2, null, 0, Now.AddDays(-3))] },
    };

    Assert.Equal(
      [HealthProblemCodes.NoInstance, HealthProblemCodes.JobsStuck, HealthProblemCodes.DeadLetters],
      Detect(snapshot).Select(p => p.Code));
  }

  [Fact]
  public void Detect_NullArguments_Throw()
  {
    // The nulls are the cases under test.
    Assert.Throws<ArgumentNullException>(() => HealthProblemDetector.Detect(null!, Thresholds, Now));
    Assert.Throws<ArgumentNullException>(() => HealthProblemDetector.Detect(Healthy(), null!, Now));
  }

  private static IReadOnlyList<HealthProblem> Detect(HealthSnapshot snapshot) =>
    HealthProblemDetector.Detect(snapshot, Thresholds, new DateTimeOffset(Now));

  private static HealthProblem Single(HealthSnapshot snapshot, string code) => Assert.Single(Detect(snapshot), p => p.Code == code);

  private static HealthSnapshot Healthy() =>
    new(Now, Now, [Check(DependencyCheckNames.PostgreSql, CheckStatus.Healthy, "Answers")], [Instance(ServiceKind.Worker, "w"), Instance(ServiceKind.Processing, "p")])
    {
      Outbox = [Indexer(pending: 0, oldest: null)],
      Search = HealthySearch(),
      LatestAppliedMigration = Migration,
    };

  private static SearchHealth HealthySearch() =>
    new("scrinium-1", new SearchIndexStats(10, 3, 1000), 10, 3, 0, Cluster(IndexHealth.Green), DiskWatermarks.Default, null, null);

  private static SearchClusterView Cluster(IndexHealth health, long usedPercent = 50) =>
    new("cluster", health, [new SearchNode("node-1", ["data", "cluster_manager"], 40, usedPercent * Gb, (100 - usedPercent) * Gb)], []);

  private static OutboxConsumerStatus Indexer(int pending, DateTime? oldest) => new(OutboxSubscriptions.SearchIndexer, pending, 0, oldest, 0);

  private static SearchIndexRebuild Rebuild() =>
    SearchIndexRebuild.Request(Identity.FromGuid(Guid.NewGuid()), 1, 0, "1s", Identity.FromGuid(Guid.NewGuid()), Now.AddHours(-1));

  private static CheckedDependency Check(string name, CheckStatus status, string description) =>
    new(name, status, TimeSpan.FromMilliseconds(5), description, CheckedDependency.NoData);

  private static InstanceHealth Instance(
    ServiceKind service,
    string id,
    InstanceState state = InstanceState.Live,
    DateTime? lastSeen = null,
    string version = "1.0",
    string migration = Migration,
    TimeSpan skew = default,
    IReadOnlyList<CheckedDependency>? checks = null)
  {
    DateTime seen = lastSeen ?? Now.AddSeconds(-5);
    IReadOnlyList<CheckedDependency> own = checks ?? (service == ServiceKind.Worker
      ? [Check(DependencyCheckNames.IndexMapping, CheckStatus.Healthy, "Up to date")]
      : []);
    HeartbeatReport report = new(id, service, "host-" + id, version, seen.AddHours(-1), seen + skew, migration, own, null);
    ServiceHeartbeat heartbeat = ServiceHeartbeat.Create(report, seen);
    if (state == InstanceState.Stopped)
    {
      heartbeat.MarkStopped(seen);
    }

    return new InstanceHealth(heartbeat, state, own);
  }
}