using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Health;

namespace Scrinium.Infrastructure.Tests;

public sealed class SystemHealthServiceTests
{
  private static readonly DateTime DatabaseNow = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);

  [Fact]
  public async Task GetSnapshotAsync_Heartbeats_GetTheirStateFromTheDatabaseClock()
  {
    FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 23, 9, 0, 5, TimeSpan.Zero));
    ServiceHeartbeat live = Heartbeat("live", DatabaseNow.AddSeconds(-20));
    ServiceHeartbeat silent = Heartbeat("silent", DatabaseNow.AddMinutes(-5));
    Mock<IHeartbeatRepository> repository = new();
    repository.Setup(r => r.GetDatabaseNowAsync(It.IsAny<CancellationToken>())).ReturnsAsync(DatabaseNow);
    repository.Setup(r => r.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([live, silent]);
    IOptions<HealthOptions> options = Options.Create(new HealthOptions());
    ServiceCollection services = new();
    services.AddLogging();
    services.AddHealthChecks().AddCheck("PostgreSQL", () => HealthCheckResult.Healthy("Answers."));
    using (ServiceProvider provider = services.BuildServiceProvider())
    using (DependencyCheckCache cache = new(time))
    {
      SystemHealthService service = new(provider.GetRequiredService<HealthCheckService>(), cache, repository.Object, time, options);

      HealthSnapshot snapshot = await service.GetSnapshotAsync(TestContext.Current.CancellationToken);

      Assert.Equal((time.GetUtcNow().UtcDateTime, DatabaseNow), (snapshot.CheckedAt, snapshot.DatabaseNow));
      Assert.Equal("PostgreSQL", Assert.Single(snapshot.ApiChecks).Name);
      Assert.Equal([("live", InstanceState.Live), ("silent", InstanceState.Silent)], snapshot.Instances.Select(i => (i.Heartbeat.InstanceId, i.State)));
      Assert.Equal("Tika", Assert.Single(snapshot.Instances[0].Checks).Name);
    }
  }

  private static ServiceHeartbeat Heartbeat(string id, DateTime seenAt) =>
    ServiceHeartbeat.Create(
      new HeartbeatReport(id, ServiceKind.Processing, "host", "1.0", seenAt.AddHours(-1), seenAt, null, [new CheckedDependency("Tika", CheckStatus.Healthy, TimeSpan.Zero, "ok", CheckedDependency.NoData)], null),
      seenAt);
}