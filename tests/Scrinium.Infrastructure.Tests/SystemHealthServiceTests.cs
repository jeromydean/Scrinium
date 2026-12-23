using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Health;

namespace Scrinium.Infrastructure.Tests;

public sealed class SystemHealthServiceTests : IDisposable
{
  private static readonly DateTime DatabaseNow = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);

  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 9, 0, 5, TimeSpan.Zero));
  private readonly Mock<IHeartbeatRepository> _heartbeats = new();
  private readonly Mock<IOutboxAdminRepository> _outbox = new();
  private readonly Mock<IProcessingQueueReader> _processing = new();
  private readonly Mock<IDatabaseStatsReader> _database = new();
  private readonly Mock<ISearchIndexAdmin> _searchAdmin = new();
  private readonly Mock<ISearchClusterReader> _cluster = new();
  private readonly Mock<ISearchRebuildSource> _source = new();
  private readonly Mock<ISearchIndexRebuildRepository> _rebuilds = new();
  private readonly ServiceProvider _provider;
  private readonly DependencyCheckCache _cache;

  public SystemHealthServiceTests()
  {
    ServiceCollection services = new();
    services.AddLogging();
    services.AddHealthChecks().AddCheck("PostgreSQL", () => HealthCheckResult.Healthy("Answers."));
    _provider = services.BuildServiceProvider();
    _cache = new DependencyCheckCache(_time);
    _heartbeats.Setup(r => r.GetDatabaseNowAsync(It.IsAny<CancellationToken>())).ReturnsAsync(DatabaseNow);
    _heartbeats.Setup(r => r.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
    _outbox.Setup(o => o.GetConsumersAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    _outbox.Setup(o => o.ListDeadLettersAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
    _processing.Setup(p => p.GetAsync(It.IsAny<DateTime>(), It.IsAny<HealthThresholds>(), It.IsAny<CancellationToken>())).ReturnsAsync(ProcessingBacklog.Empty);
    _rebuilds.Setup(r => r.ListRecentAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
  }

  public void Dispose()
  {
    _cache.Dispose();
    _provider.Dispose();
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  [Fact]
  public async Task GetSnapshotAsync_Heartbeats_GetTheirStateFromTheDatabaseClock()
  {
    ServiceHeartbeat live = Heartbeat("live", DatabaseNow.AddSeconds(-20));
    ServiceHeartbeat silent = Heartbeat("silent", DatabaseNow.AddMinutes(-5));
    _heartbeats.Setup(r => r.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([live, silent]);

    HealthSnapshot snapshot = await Service().GetSnapshotAsync(Ct);

    Assert.Equal((_time.GetUtcNow().UtcDateTime, DatabaseNow), (snapshot.CheckedAt, snapshot.DatabaseNow));
    Assert.Equal("PostgreSQL", Assert.Single(snapshot.ApiChecks).Name);
    Assert.Equal([("live", InstanceState.Live), ("silent", InstanceState.Silent)], snapshot.Instances.Select(i => (i.Heartbeat.InstanceId, i.State)));
    Assert.Equal("Tika", Assert.Single(snapshot.Instances[0].Checks).Name);
  }

  [Fact]
  public async Task GetSnapshotAsync_Outbox_ReadsEveryConsumerSinceAnHourAgoAndGroupsDeadLetters()
  {
    _outbox.Setup(o => o.ListDeadLettersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
    [
      DeadLetterOf("Timeout after 300 ms", DatabaseNow.AddMinutes(-2)),
      DeadLetterOf("Timeout after 912 ms", DatabaseNow.AddMinutes(-1)),
    ]);

    HealthSnapshot snapshot = await Service().GetSnapshotAsync(Ct);

    _outbox.Verify(o => o.GetConsumersAsync(OutboxSubscriptions.Default.Consumers, _time.GetUtcNow().UtcDateTime.AddHours(-1), It.IsAny<CancellationToken>()), Times.Once);
    DeadLetterGroup group = Assert.Single(snapshot.DeadLetterGroups);
    Assert.Equal(("Timeout after <n> ms", 2), (group.Key, group.Count));
  }

  [Fact]
  public async Task GetSnapshotAsync_OpenSearchDown_KeepsTheDatabaseCountsAndLeavesTheClusterEmpty()
  {
    _source.Setup(s => s.CountSheetsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(7);
    _searchAdmin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("Connection refused"));

    HealthSnapshot snapshot = await Service().GetSnapshotAsync(Ct);

    Assert.NotNull(snapshot.Search);
    Assert.Equal((7L, (SearchClusterView?)null, (SearchIndexStats?)null), (snapshot.Search.StoredSheets, snapshot.Search.Cluster, snapshot.Search.Live));
  }

  [Fact]
  public async Task GetSnapshotAsync_Search_ReadsTheLiveIndexClusterAndWatermarks()
  {
    SearchClusterView cluster = new("c", IndexHealth.Green, [], []);
    _searchAdmin.Setup(a => a.GetLiveIndexAsync(It.IsAny<CancellationToken>())).ReturnsAsync("scrinium-1");
    _searchAdmin.Setup(a => a.GetSettingsAsync("scrinium-1", It.IsAny<CancellationToken>())).ReturnsAsync(new SearchIndexSettings("scrinium-1", 1, 2, "1s", null));
    _cluster.Setup(c => c.GetIndexStatsAsync("scrinium-1", It.IsAny<CancellationToken>())).ReturnsAsync(new SearchIndexStats(5, 2, 100));
    _cluster.Setup(c => c.GetClusterAsync(It.IsAny<CancellationToken>())).ReturnsAsync(cluster);
    _cluster.Setup(c => c.GetDiskWatermarksAsync(It.IsAny<CancellationToken>())).ReturnsAsync(DiskWatermarks.Default);

    HealthSnapshot snapshot = await Service().GetSnapshotAsync(Ct);

    Assert.NotNull(snapshot.Search);
    Assert.Equal(("scrinium-1", 2, 5L), (snapshot.Search.LiveIndex, snapshot.Search.Replicas, snapshot.Search.Live?.Sheets));
    Assert.Same(cluster, snapshot.Search.Cluster);
    Assert.Same(DiskWatermarks.Default, snapshot.Search.Watermarks);
  }

  [Fact]
  public async Task ProblemsOf_NoWorkerReported_ReportsMissingInstances()
  {
    SystemHealthService service = Service();

    IReadOnlyList<HealthProblem> problems = service.ProblemsOf(await service.GetSnapshotAsync(Ct));

    Assert.Equal(2, problems.Count(p => p.Code == HealthProblemCodes.NoInstance));
  }

  private SystemHealthService Service() =>
    new(
      _provider.GetRequiredService<HealthCheckService>(),
      _cache,
      _heartbeats.Object,
      _outbox.Object,
      _processing.Object,
      _database.Object,
      _searchAdmin.Object,
      _cluster.Object,
      _source.Object,
      _rebuilds.Object,
      _time,
      Options.Create(new HealthOptions()));

  private static DeadLetter DeadLetterOf(string error, DateTime createdAt) =>
    new(Identity.FromGuid(Guid.NewGuid()), OutboxSubscriptions.SearchIndexer, "SheetIndexed", null, null, 5, error, createdAt);

  private static ServiceHeartbeat Heartbeat(string id, DateTime seenAt) =>
    ServiceHeartbeat.Create(
      new HeartbeatReport(id, ServiceKind.Processing, "host", "1.0", seenAt.AddHours(-1), seenAt, null, [new CheckedDependency("Tika", CheckStatus.Healthy, TimeSpan.Zero, "ok", CheckedDependency.NoData)], null),
      seenAt);
}