using Scrinium.Core.Health;

namespace Scrinium.Core.Tests;

public sealed class IndexMappingReportTests
{
  private static readonly DateTime Seen = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);

  [Fact]
  public void Latest_TwoRunningWorkers_IsTheNewestOnesCheck()
  {
    ServiceHeartbeat older = Worker("w-1", CheckStatus.Healthy, Seen);
    ServiceHeartbeat newer = Worker("w-2", CheckStatus.Unhealthy, Seen.AddSeconds(10));

    Assert.Equal(CheckStatus.Unhealthy, IndexMappingReport.Latest([older, newer])?.Status);
    Assert.True(IndexMappingReport.NeedsRebuild([older, newer]));
  }

  [Fact]
  public void Latest_NewestWorkerStopped_IgnoresIt()
  {
    ServiceHeartbeat running = Worker("w-1", CheckStatus.Healthy, Seen);
    ServiceHeartbeat stopped = Worker("w-2", CheckStatus.Unhealthy, Seen.AddSeconds(10));
    stopped.MarkStopped(Seen.AddSeconds(11));

    Assert.False(IndexMappingReport.NeedsRebuild([running, stopped]));
  }

  [Fact]
  public void Latest_NoWorker_IsNull()
  {
    ServiceHeartbeat api = ServiceHeartbeat.Create(HeartbeatStatesTests.Report("api-1") with { Service = ServiceKind.Api }, Seen);

    Assert.Null(IndexMappingReport.Latest([api]));
    Assert.False(IndexMappingReport.NeedsRebuild([]));
  }

  private static ServiceHeartbeat Worker(string id, CheckStatus status, DateTime seen) =>
    ServiceHeartbeat.Create(
      HeartbeatStatesTests.Report(id, [new CheckedDependency(DependencyCheckNames.IndexMapping, status, TimeSpan.Zero, "x", CheckedDependency.NoData)]),
      seen);
}