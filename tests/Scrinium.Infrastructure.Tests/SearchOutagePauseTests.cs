using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Outbox;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Infrastructure.Tests;

public class SearchOutagePauseTests
{
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero));
  private readonly SearchOutagePause _pause;

  public SearchOutagePauseTests()
  {
    _pause = new SearchOutagePause(_time);
  }

  [Fact]
  public async Task IsOpenAsync_NoOutage_IsOpenForTheSearchIndexer()
  {
    Assert.Equal(OutboxSubscriptions.SearchIndexer, _pause.Consumer);
    Assert.True(await _pause.IsOpenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IsOpenAsync_AfterAnOutage_IsClosedUntilThePauseIsOver()
  {
    TimeSpan pause = _pause.Start();

    _time.Advance(pause - TimeSpan.FromMilliseconds(1));
    Assert.False(await _pause.IsOpenAsync(TestContext.Current.CancellationToken));
    _time.Advance(TimeSpan.FromMilliseconds(1));
    Assert.True(await _pause.IsOpenAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public void Start_OutagesInARow_DoublesUpToAMinute()
  {
    Assert.Equal([5, 10, 20, 40, 60, 60], Enumerable.Range(0, 6).Select(_ => _pause.Start().TotalSeconds));
  }

  [Fact]
  public async Task Reset_AfterOutages_OpensAndStartsOver()
  {
    _pause.Start();
    _pause.Start();

    _pause.Reset();

    Assert.True(await _pause.IsOpenAsync(TestContext.Current.CancellationToken));
    Assert.Equal(SearchOutagePause.FirstPause, _pause.Start());
  }

  [Fact]
  public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => new SearchOutagePause(null!));
  }
}