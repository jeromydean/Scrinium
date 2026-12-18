using Scrinium.Client.Viewing;

namespace Scrinium.Client.Tests;

public class PageCacheTests
{
  [Fact]
  public void TryGet_AddedPage_ReturnsIt()
  {
    PageCache cache = new(3);
    Guid id = Guid.NewGuid();
    cache.Add(id, [1, 2]);

    Assert.True(cache.TryGet(id, out byte[] pdf));
    Assert.Equal([1, 2], pdf);
  }

  [Fact]
  public void TryGet_UnknownPage_ReturnsFalse()
  {
    PageCache cache = new(3);

    Assert.False(cache.TryGet(Guid.NewGuid(), out byte[] pdf));
    Assert.Empty(pdf);
  }

  [Fact]
  public void Add_OverCapacity_DropsTheLeastRecentlyUsed()
  {
    PageCache cache = new(10);
    List<Guid> ids = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToList();
    for (int i = 0; i < 10; i++)
    {
      cache.Add(ids[i], [(byte)i]);
    }

    // Using page 0 makes page 1 the least recently used.
    Assert.True(cache.TryGet(ids[0], out _));
    cache.Add(ids[10], [10]);

    Assert.Equal(10, cache.Count);
    Assert.True(cache.Contains(ids[0]));
    Assert.False(cache.Contains(ids[1]));
    Assert.True(cache.Contains(ids[10]));
  }

  [Fact]
  public void Contains_DoesNotCountAsAUse()
  {
    PageCache cache = new(2);
    Guid first = Guid.NewGuid();
    Guid second = Guid.NewGuid();
    cache.Add(first, [1]);
    cache.Add(second, [2]);

    Assert.True(cache.Contains(first));
    cache.Add(Guid.NewGuid(), [3]);

    Assert.False(cache.Contains(first));
    Assert.True(cache.Contains(second));
  }

  [Fact]
  public void Add_SamePageAgain_ReplacesItWithoutGrowing()
  {
    PageCache cache = new(2);
    Guid id = Guid.NewGuid();
    cache.Add(id, [1]);

    cache.Add(id, [2]);

    Assert.Equal(1, cache.Count);
    Assert.True(cache.TryGet(id, out byte[] pdf));
    Assert.Equal([2], pdf);
  }

  [Fact]
  public void Clear_Always_DropsEveryPage()
  {
    PageCache cache = new(2);
    cache.Add(Guid.NewGuid(), [1]);

    cache.Clear();

    Assert.Equal(0, cache.Count);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void Constructor_CapacityBelowOne_ThrowsArgumentOutOfRangeException(int capacity)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => new PageCache(capacity));
  }
}