using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Containers.Tests;

// PostgresIndexWriteLock's advisory locks on PostgreSQL: holders of a shared key take turns, holders of
// different keys don't wait, and the ascending lock order keeps opposite key orders from deadlocking.
// Every test uses fresh random ids, so tests of the class never share a key.
public sealed class IndexWriteLockTests
{
  private static readonly TimeSpan StillWaiting = TimeSpan.FromMilliseconds(500);
  private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

  private readonly PostgresFixture _postgres;

  public IndexWriteLockTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task AcquireAsync_OverlappingKeyHeld_WaitsUntilTheHolderReleases()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Identity shared = NewId();

    await using (ScriniumDbContext holderContext = database.CreateContext())
    await using (ScriniumDbContext waiterContext = database.CreateContext())
    {
      IAsyncDisposable held = await new PostgresIndexWriteLock(holderContext).AcquireAsync([NewId(), shared], ct);

      Task<IAsyncDisposable> waiting = new PostgresIndexWriteLock(waiterContext).AcquireAsync([shared, NewId()], ct);
      Task first = await Task.WhenAny(waiting, Task.Delay(StillWaiting, ct));
      Assert.NotSame(waiting, first);

      await held.DisposeAsync();
      await using (await waiting.WaitAsync(Limit, ct))
      {
      }
    }
  }

  [ContainerFact]
  public async Task AcquireAsync_DisjointKeys_DoesNotWait()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    await using (ScriniumDbContext holderContext = database.CreateContext())
    await using (ScriniumDbContext otherContext = database.CreateContext())
    await using (await new PostgresIndexWriteLock(holderContext).AcquireAsync([NewId(), NewId()], ct))
    {
      await using (await new PostgresIndexWriteLock(otherContext).AcquireAsync([NewId(), NewId()], ct).WaitAsync(Limit, ct))
      {
      }
    }
  }

  [ContainerFact]
  public async Task AcquireAsync_SameKeysInOppositeOrders_AllHoldersFinishWithoutADeadlock()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    Identity a = NewId();
    Identity b = NewId();

    // Locking in the given order would let one holder take a while the other takes b, then wait forever.
    await Task.WhenAll(
      HoldRepeatedlyAsync(database, [a, b], ct),
      HoldRepeatedlyAsync(database, [b, a], ct)).WaitAsync(Limit, ct);
  }

  [ContainerFact]
  public async Task AcquireAsync_NoKeys_ReturnsAHandleThatReleases()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    await using (ScriniumDbContext context = database.CreateContext())
    {
      await using (await new PostgresIndexWriteLock(context).AcquireAsync([], ct))
      {
      }

      // The handle ended its transaction, so the context can start another.
      await using (await new PostgresIndexWriteLock(context).AcquireAsync([NewId()], ct))
      {
      }
    }
  }

  private static async Task HoldRepeatedlyAsync(PostgresTestDatabase database, Identity[] keys, CancellationToken ct)
  {
    for (int i = 0; i < 20; i++)
    {
      await using (ScriniumDbContext context = database.CreateContext())
      await using (await new PostgresIndexWriteLock(context).AcquireAsync(keys, ct))
      {
        await Task.Delay(TimeSpan.FromMilliseconds(5), ct);
      }
    }
  }

  private static Identity NewId() => Identity.FromGuid(Guid.NewGuid());
}