using System.Buffers.Binary;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;

namespace Scrinium.Infrastructure.Tests;

public class UuidV7IdGeneratorTests
{
  private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, 123, TimeSpan.Zero);

  [Fact]
  public void NewId_AnyTime_IsVersion7WithRfc9562Variant()
  {
    UuidV7IdGenerator generator = new(new FakeTimeProvider(Now));

    Guid id = generator.NewId().Value;

    Assert.Equal(7, id.Version);
    // RFC 9562 variant: the top two bits of octet 8 are 10, so its top four bits are 8 to 11.
    Assert.InRange(id.Variant, 0b1000, 0b1011);
  }

  [Fact]
  public void NewId_FixedTime_First48BitsAreUnixMilliseconds()
  {
    UuidV7IdGenerator generator = new(new FakeTimeProvider(Now));

    byte[] bytes = generator.NewId().Value.ToByteArray(bigEndian: true);

    byte[] timestamp = new byte[8];
    bytes.AsSpan(0, 6).CopyTo(timestamp.AsSpan(2));
    Assert.Equal(Now.ToUnixTimeMilliseconds(), BinaryPrimitives.ReadInt64BigEndian(timestamp));
  }

  [Fact]
  public void NewId_ManyIdsAtOneFixedTime_AreAllDistinct()
  {
    UuidV7IdGenerator generator = new(new FakeTimeProvider(Now));

    HashSet<Identity> ids = Enumerable.Range(0, 10_000).Select(_ => generator.NewId()).ToHashSet();

    Assert.Equal(10_000, ids.Count);
  }

  [Fact]
  public void NewId_OneMillisecondLater_SortsAfterInPostgresByteOrder()
  {
    FakeTimeProvider time = new(Now);
    UuidV7IdGenerator generator = new(time);
    Identity earlier = generator.NewId();

    time.Advance(TimeSpan.FromMilliseconds(1));
    Identity later = generator.NewId();

    // PostgreSQL compares uuid values byte by byte, most significant first.
    int comparison = earlier.Value.ToByteArray(bigEndian: true).AsSpan().SequenceCompareTo(later.Value.ToByteArray(bigEndian: true));
    Assert.True(comparison < 0);
  }

  [Fact]
  public void Constructor_NullTimeProvider_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => new UuidV7IdGenerator(null!));
  }
}