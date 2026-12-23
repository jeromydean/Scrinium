using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Uploads;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Infrastructure.Tests;

public sealed class IndexStatusCacheTests : IDisposable
{
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 14, 0, 0, TimeSpan.Zero));
  private readonly IndexStatusCache _cache;

  public IndexStatusCacheTests()
  {
    _cache = new IndexStatusCache(_time);
  }

  [Fact]
  public async Task GetAsync_ConcurrentCallersOfAStaleValue_ShareOneRead()
  {
    int reads = 0;
    TaskCompletionSource<IndexStatus> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Task<IndexStatus> Read(CancellationToken ct)
    {
      Interlocked.Increment(ref reads);
      return gate.Task;
    }

    Task<IndexStatus> first = _cache.GetAsync(Read, TestContext.Current.CancellationToken);
    Task<IndexStatus> second = _cache.GetAsync(Read, TestContext.Current.CancellationToken);
    gate.SetResult(new IndexStatus(3, 0, null));

    Assert.Equal((3, 3), ((await first).PendingChanges, (await second).PendingChanges));
    Assert.Equal(1, reads);
  }

  [Fact]
  public async Task GetAsync_AfterTheDuration_ReadsAgain()
  {
    int reads = 0;
    Task<IndexStatus> Read(CancellationToken ct) => Task.FromResult(new IndexStatus(++reads, 0, null));

    await _cache.GetAsync(Read, TestContext.Current.CancellationToken);
    _time.Advance(IndexStatusCache.Duration - TimeSpan.FromTicks(1));
    Assert.Equal(1, (await _cache.GetAsync(Read, TestContext.Current.CancellationToken)).PendingChanges);
    _time.Advance(TimeSpan.FromTicks(1));
    Assert.Equal(2, (await _cache.GetAsync(Read, TestContext.Current.CancellationToken)).PendingChanges);
  }

  [Fact]
  public async Task GetAsync_NullRead_ThrowsArgumentNullException()
  {
    await Assert.ThrowsAsync<ArgumentNullException>(() => _cache.GetAsync(null!, TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new IndexStatusCache(null!));
  }

  public void Dispose() => _cache.Dispose();
}