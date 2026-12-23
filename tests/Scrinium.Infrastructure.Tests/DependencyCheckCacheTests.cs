using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Health;
using Scrinium.Infrastructure.Health;

namespace Scrinium.Infrastructure.Tests;

public sealed class DependencyCheckCacheTests
{
  [Fact]
  public async Task GetAsync_WithinTenSeconds_RunsTheChecksOnce()
  {
    FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));
    int runs = 0;
    using (DependencyCheckCache cache = new(time))
    {
      Task<IReadOnlyList<CheckedDependency>> Run(CancellationToken ct)
      {
        runs++;
        return Task.FromResult<IReadOnlyList<CheckedDependency>>([]);
      }

      await cache.GetAsync(Run, TestContext.Current.CancellationToken);
      time.Advance(TimeSpan.FromSeconds(9));
      await cache.GetAsync(Run, TestContext.Current.CancellationToken);
      Assert.Equal(1, runs);

      time.Advance(TimeSpan.FromSeconds(1));
      await cache.GetAsync(Run, TestContext.Current.CancellationToken);
      Assert.Equal(2, runs);
    }
  }
}