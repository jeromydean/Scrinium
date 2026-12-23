using Scrinium.Core.Health;

namespace Scrinium.Core.Tests;

public sealed class ServiceHeartbeatTests
{
  private static readonly DateTime Seen = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);

  [Fact]
  public void Create_Report_KeepsEveryValueAndTheDatabaseTime()
  {
    CheckedDependency check = new("PostgreSQL", CheckStatus.Healthy, TimeSpan.FromMilliseconds(12), "Answers.", CheckedDependency.NoData);
    HeartbeatReport report = HeartbeatStatesTests.Report("worker-1", [check]) with { CurrentWork = "2 jobs" };

    ServiceHeartbeat heartbeat = ServiceHeartbeat.Create(report, Seen.AddSeconds(3));

    Assert.Equal(("worker-1", ServiceKind.Worker, "host", "1.0.0", "2 jobs"), (heartbeat.InstanceId, heartbeat.Service, heartbeat.Host, heartbeat.Version, heartbeat.CurrentWork));
    Assert.Equal((Seen, Seen.AddSeconds(3), (DateTime?)null), (heartbeat.ReportedAt, heartbeat.LastSeenAt, heartbeat.StoppedAt));
    CheckedDependency read = Assert.Single(heartbeat.ReadChecks());
    Assert.Equal(("PostgreSQL", CheckStatus.Healthy, TimeSpan.FromMilliseconds(12), "Answers."), (read.Name, read.Status, read.Duration, read.Description));
  }

  [Fact]
  public void Create_LongValues_AreCutToTheirColumns()
  {
    HeartbeatReport report = HeartbeatStatesTests.Report() with { Host = new string('h', 500), CurrentWork = new string('w', 500) };

    ServiceHeartbeat heartbeat = ServiceHeartbeat.Create(report, Seen);

    Assert.Equal((ServiceHeartbeat.MaxHostLength, ServiceHeartbeat.MaxCurrentWorkLength), (heartbeat.Host.Length, heartbeat.CurrentWork?.Length));
  }

  [Fact]
  public void Create_BlankInstanceId_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => ServiceHeartbeat.Create(HeartbeatStatesTests.Report(" "), Seen));
  }
}