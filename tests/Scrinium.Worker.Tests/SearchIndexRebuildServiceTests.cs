using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Worker.Tests;

public class SearchIndexRebuildServiceTests
{
  private static readonly OutboxWorkerId WorkerId = new("worker-a");
  private readonly Mock<ISearchIndexRebuildRepository> _rebuilds = new();
  private readonly Mock<ISearchIndexAdmin> _admin = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));

  [Fact]
  public async Task RunOnceAsync_NothingToClaim_ReturnsFalse()
  {
    using (ServiceProvider services = BuildServices())
    {
      bool ran = await CreateService(services).RunOnceAsync(TestContext.Current.CancellationToken);

      Assert.False(ran);
      _rebuilds.Verify(r => r.ClaimAsync(WorkerId.Value, SearchIndexRebuildRunner.Lease, It.IsAny<CancellationToken>()), Times.Once);
    }
  }

  [Fact]
  public async Task RunOnceAsync_RebuildClaimed_RunsItWithTheRunnerAsThisWorker()
  {
    SearchIndexRebuild rebuild = TestRebuilds.InState(SearchIndexRebuildState.Building);
    rebuild.RequestCancel();
    _rebuilds.Setup(r => r.ClaimAsync(WorkerId.Value, SearchIndexRebuildRunner.Lease, It.IsAny<CancellationToken>())).ReturnsAsync(rebuild);

    using (ServiceProvider services = BuildServices())
    {
      bool ran = await CreateService(services).RunOnceAsync(TestContext.Current.CancellationToken);

      Assert.True(ran);
      _admin.Verify(a => a.DeleteIndexAsync("scrinium-20261223100000", It.IsAny<CancellationToken>()), Times.Once);
      _rebuilds.Verify(r => r.FinishAsync(rebuild.Id, WorkerId.Value, SearchIndexRebuildState.Cancelled, null, It.IsAny<CancellationToken>()), Times.Once);
    }
  }

  private SearchIndexRebuildService CreateService(ServiceProvider services) =>
    new(services.GetRequiredService<IServiceScopeFactory>(), WorkerId, _time, NullLogger<SearchIndexRebuildService>.Instance);

  private ServiceProvider BuildServices()
  {
    ServiceCollection services = new();
    services.AddSingleton(_rebuilds.Object);
    services.AddSingleton(new Mock<ISearchRebuildSource>().Object);
    services.AddSingleton(new Mock<ISheetRepository>().Object);
    services.AddSingleton(new Mock<IBundleRepository>().Object);
    services.AddSingleton(new SheetIndexEntryBuilder(new Mock<ISourceFileRepository>().Object, new Mock<ISheetRepository>().Object));
    services.AddSingleton(new Mock<ISearchService>().Object);
    services.AddSingleton(_admin.Object);
    services.AddSingleton(new Mock<IIndexWriteLock>().Object);
    services.AddSingleton(new CurrentWork());
    services.AddSingleton<TimeProvider>(_time);
    services.AddLogging();
    services.AddScoped<SearchIndexRebuildRunner>();
    return services.BuildServiceProvider();
  }
}