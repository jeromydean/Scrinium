using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Infrastructure.Health.Checks;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Infrastructure.Tests;

public class SearchMappingStateTests
{
  [Fact]
  public void SetOutOfDate_FirstTime_IsNewsAndKeepsTheProblem()
  {
    SearchMappingState state = new();

    Assert.True(state.SetOutOfDate("Field 'x' changed."));
    Assert.False(state.SetOutOfDate("Field 'x' changed."));
    Assert.Equal((SearchMappingStatus.OutOfDate, "Field 'x' changed."), (state.Status, state.Problem));
  }

  [Fact]
  public void SetUpToDate_AfterOutOfDate_ClearsTheProblem()
  {
    SearchMappingState state = new();
    state.SetOutOfDate("Field 'x' changed.");

    state.SetUpToDate();

    Assert.Equal((SearchMappingStatus.UpToDate, (string?)null), (state.Status, state.Problem));
  }

  [Fact]
  public async Task IndexMappingCheck_EachStatus_ReportsHealthyUnhealthyOrDegraded()
  {
    SearchMappingState state = new();
    IndexMappingCheck check = new(state);
    CancellationToken ct = TestContext.Current.CancellationToken;

    HealthCheckResult unknown = await check.CheckHealthAsync(new HealthCheckContext(), ct);
    state.SetOutOfDate("Field 'x' changed; rebuild the search index.");
    HealthCheckResult outOfDate = await check.CheckHealthAsync(new HealthCheckContext(), ct);
    state.SetUpToDate();
    HealthCheckResult upToDate = await check.CheckHealthAsync(new HealthCheckContext(), ct);

    Assert.Equal(HealthStatus.Degraded, unknown.Status);
    Assert.Equal((HealthStatus.Unhealthy, "Field 'x' changed; rebuild the search index."), (outOfDate.Status, outOfDate.Description));
    Assert.Equal(HealthStatus.Healthy, upToDate.Status);
  }
}