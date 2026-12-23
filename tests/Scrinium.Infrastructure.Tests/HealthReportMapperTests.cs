using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Core.Health;
using Scrinium.Infrastructure.Health;

namespace Scrinium.Infrastructure.Tests;

// ADMIN-1: what the health checks' report becomes in a heartbeat (the slow limit, timeouts, exceptions, numbers).
public sealed class HealthReportMapperTests
{
  private static readonly HealthOptions Options = new();

  [Fact]
  public void ToCheck_QuickHealthyEntry_IsHealthyWithItsDescriptionAndNumbers()
  {
    HealthReportEntry entry = new(HealthStatus.Healthy, "Cluster is green.", TimeSpan.FromMilliseconds(40), null, new Dictionary<string, object> { ["nodes"] = 1, ["name"] = "c" });

    CheckedDependency check = HealthReportMapper.ToCheck("OpenSearch", entry, Options);

    Assert.Equal(("OpenSearch", CheckStatus.Healthy, "Cluster is green.", TimeSpan.FromMilliseconds(40)), (check.Name, check.Status, check.Description, check.Duration));
    Assert.Equal(new Dictionary<string, long> { ["nodes"] = 1 }, check.Data);
  }

  [Fact]
  public void ToCheck_HealthyButSlowerThanTheLimit_IsDegraded()
  {
    HealthReportEntry entry = new(HealthStatus.Healthy, "Cluster is green.", TimeSpan.FromMilliseconds(1400), null, null);

    CheckedDependency check = HealthReportMapper.ToCheck("OpenSearch", entry, Options);

    Assert.Equal((CheckStatus.Degraded, "Slow: answered in 1.4 s (over 1 s). Cluster is green."), (check.Status, check.Description));
  }

  [Fact]
  public void ToCheck_ExactlyAtTheSlowLimit_StaysHealthy()
  {
    HealthReportEntry entry = new(HealthStatus.Healthy, "ok", TimeSpan.FromSeconds(1), null, null);

    Assert.Equal(CheckStatus.Healthy, HealthReportMapper.ToCheck("A", entry, Options).Status);
  }

  [Fact]
  public void ToCheck_StoppedByItsTimeout_ReadsNoAnswerWithinTheTimeout()
  {
    HealthReportEntry entry = new(HealthStatus.Unhealthy, "A timeout occurred while running check.", TimeSpan.FromSeconds(5), new OperationCanceledException(), null);

    CheckedDependency check = HealthReportMapper.ToCheck("Tika", entry, Options);

    Assert.Equal((CheckStatus.Unhealthy, "No answer within 5 s."), (check.Status, check.Description));
  }

  [Fact]
  public void ToCheck_CheckThrewWithoutADescription_KeepsTheExceptionsMessage()
  {
    HealthReportEntry entry = new(HealthStatus.Unhealthy, null, TimeSpan.FromMilliseconds(3), new HttpRequestException("Connection refused"), null);

    CheckedDependency check = HealthReportMapper.ToCheck("Blob storage", entry, Options);

    Assert.Equal((CheckStatus.Unhealthy, "Connection refused"), (check.Status, check.Description));
  }

  [Fact]
  public void ToChecks_EmptyReport_GivesNoChecks()
  {
    HealthReport report = new(new Dictionary<string, HealthReportEntry>(), TimeSpan.Zero);

    Assert.Empty(HealthReportMapper.ToChecks(report, Options));
  }

  [Theory]
  [InlineData(350, "350 ms")]
  [InlineData(1000, "1 s")]
  [InlineData(5000, "5 s")]
  [InlineData(1440, "1.4 s")]
  public void FormatDuration_Milliseconds_ReadsForAdmins(int milliseconds, string expected)
  {
    Assert.Equal(expected, HealthReportMapper.FormatDuration(TimeSpan.FromMilliseconds(milliseconds)));
  }
}