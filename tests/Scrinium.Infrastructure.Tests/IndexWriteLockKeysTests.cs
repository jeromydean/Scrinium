using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Infrastructure.Tests;

public class IndexWriteLockKeysTests
{
  [Fact]
  public void For_KnownGuid_IsTheXorOfItsTwoLittleEndianHalves()
  {
    // Bytes (Guid layout): 33 22 11 00 55 44 77 66 | 88 99 AA BB CC DD EE FF.
    Identity id = new(Guid.Parse("00112233-4455-6677-8899-aabbccddeeff"));

    long expected = 0x6677445500112233L ^ unchecked((long)0xFFEEDDCCBBAA9988UL);

    Assert.Equal(expected, IndexWriteLockKeys.For(id));
  }

  [Fact]
  public void For_SameGuidTwice_GivesTheSameKey()
  {
    Guid guid = Guid.NewGuid();

    Assert.Equal(IndexWriteLockKeys.For(new Identity(guid)), IndexWriteLockKeys.For(new Identity(guid)));
  }

  [Fact]
  public void InLockOrder_IdsWithRepeats_ReturnsDistinctKeysAscending()
  {
    Identity[] ids = [.. Enumerable.Range(0, 20).Select(_ => Identity.FromGuid(Guid.NewGuid()))];

    IReadOnlyList<long> keys = IndexWriteLockKeys.InLockOrder([.. ids, ids[3], ids[7]]);

    Assert.Equal(ids.Select(IndexWriteLockKeys.For).Distinct().Order(), keys);
  }

  [Fact]
  public void InLockOrder_NoIds_ReturnsEmpty()
  {
    Assert.Empty(IndexWriteLockKeys.InLockOrder([]));
  }

  [Fact]
  public void For_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => IndexWriteLockKeys.For(null!)); // null! tests the guard.
  }
}