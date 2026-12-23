using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Health;

namespace Scrinium.Infrastructure.Tests;

public sealed class HeartbeatServiceTests
{
  private static readonly DateTimeOffset Start = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly FakeTimeProvider _time = new(Start);
  private readonly Mock<IHeartbeatRepository> _repository = new();
  private readonly List<HeartbeatReport> _reports = [];
  private readonly CurrentWork _work = new();

  public HeartbeatServiceTests()
  {
    _repository
      .Setup(r => r.UpsertAsync(It.IsAny<HeartbeatReport>(), It.IsAny<CancellationToken>()))
      .Callback<HeartbeatReport, CancellationToken>((report, _) =>
      {
        lock (_reports)
        {
          _reports.Add(report);
        }
      })
      .Returns(Task.CompletedTask);
  }

  [Fact]
  public async Task ExecuteAsync_EachInterval_WritesARowWithTheChecks()
  {
    using (HeartbeatService service = Create(("PostgreSQL", HealthCheckResult.Healthy("Answers."))))
    {
      _work.SetActivity("Rebuilding the search index");
      await service.StartAsync(TestContext.Current.CancellationToken);
      await WaitForReportsAsync(1);

      _time.Advance(TimeSpan.FromSeconds(30));
      await WaitForReportsAsync(2);
      await service.StopAsync(TestContext.Current.CancellationToken);
    }

    HeartbeatReport second = _reports[1];
    Assert.Equal(("worker-1", ServiceKind.Worker, "host-a", "1.2.3"), (second.InstanceId, second.Service, second.Host, second.Version));
    Assert.Equal((Start.UtcDateTime.AddMinutes(-1), Start.UtcDateTime.AddSeconds(30)), (second.StartedAt, second.ReportedAt));
    Assert.Equal(ScriniumMigrations.LatestKnown, second.MigrationId);
    Assert.Equal("Rebuilding the search index", second.CurrentWork);
    CheckedDependency check = Assert.Single(second.Checks);
    Assert.Equal(("PostgreSQL", CheckStatus.Healthy, "Answers."), (check.Name, check.Status, check.Description));
  }

  [Fact]
  public async Task ExecuteAsync_BeforeTheInterval_WritesNoSecondRow()
  {
    using (HeartbeatService service = Create())
    {
      await service.StartAsync(TestContext.Current.CancellationToken);
      await WaitForReportsAsync(1);

      _time.Advance(TimeSpan.FromSeconds(29));
      await Task.Delay(100, TestContext.Current.CancellationToken);
      await service.StopAsync(TestContext.Current.CancellationToken);
    }

    Assert.Single(_reports);
  }

  [Fact]
  public async Task StopAsync_CleanShutdown_MarksTheRowStopped()
  {
    using (HeartbeatService service = Create())
    {
      await service.StartAsync(TestContext.Current.CancellationToken);
      await WaitForReportsAsync(1);

      await service.StopAsync(TestContext.Current.CancellationToken);
    }

    _repository.Verify(r => r.MarkStoppedAsync("worker-1", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task BeatAsync_RepositoryFails_DoesNotThrow()
  {
    _repository.Setup(r => r.UpsertAsync(It.IsAny<HeartbeatReport>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("database down"));
    using (HeartbeatService service = Create())
    {
      await service.BeatAsync(TestContext.Current.CancellationToken);
    }

    _repository.Verify(r => r.UpsertAsync(It.IsAny<HeartbeatReport>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task BeatAsync_Pruner_DeletesOldRowsAtMostHourly()
  {
    using (HeartbeatService service = Create(prunes: true))
    {
      await service.BeatAsync(TestContext.Current.CancellationToken);
      _time.Advance(TimeSpan.FromMinutes(30));
      await service.BeatAsync(TestContext.Current.CancellationToken);
      _time.Advance(TimeSpan.FromMinutes(31));
      await service.BeatAsync(TestContext.Current.CancellationToken);
    }

    _repository.Verify(r => r.PruneAsync(TimeSpan.FromDays(1), It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task BeatAsync_NotAPruner_NeverPrunes()
  {
    using (HeartbeatService service = Create())
    {
      await service.BeatAsync(TestContext.Current.CancellationToken);
    }

    _repository.Verify(r => r.PruneAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  private HeartbeatService Create(params (string Name, HealthCheckResult Result)[] checks) => Create(false, checks);

  // The real health check service with checks that answer at once; the repository is mocked.
  private HeartbeatService Create(bool prunes, params (string Name, HealthCheckResult Result)[] checks)
  {
    IOptions<HealthOptions> options = Options.Create(new HealthOptions());
    ServiceCollection services = new();
    services.AddLogging();
    services.AddSingleton(_repository.Object);
    IHealthChecksBuilder health = services.AddHealthChecks();
    foreach ((string name, HealthCheckResult result) in checks)
    {
      health.AddCheck(name, () => result);
    }

    ServiceProvider provider = services.BuildServiceProvider();
    HeartbeatIdentity identity = new(ServiceKind.Worker, "worker-1", "host-a", "1.2.3", Start.UtcDateTime.AddMinutes(-1), prunes);
    return new HeartbeatService(provider.GetRequiredService<IServiceScopeFactory>(), identity, _work, _time, options, NullLogger<HeartbeatService>.Instance);
  }

  private async Task WaitForReportsAsync(int count)
  {
    for (int i = 0; i < 500; i++)
    {
      lock (_reports)
      {
        if (_reports.Count >= count)
        {
          return;
        }
      }

      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    Assert.Fail("Expected " + count + " heartbeats.");
  }
}