using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Infrastructure.Tests;

public class NoIndexWriteLockTests
{
  [Fact]
  public async Task AcquireAsync_SameKeysTwice_NeitherWaits()
  {
    NoIndexWriteLock writeLock = new();
    Identity[] keys = [Identity.FromGuid(Guid.NewGuid())];

    await using (await writeLock.AcquireAsync(keys, TestContext.Current.CancellationToken))
    await using (await writeLock.AcquireAsync(keys, TestContext.Current.CancellationToken))
    {
      // Both acquired: the no-op lock never blocks.
    }
  }

  [Fact]
  public async Task AcquireAsync_NullKeys_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    await Assert.ThrowsAsync<ArgumentNullException>(() => new NoIndexWriteLock().AcquireAsync(null!, TestContext.Current.CancellationToken));
  }
}