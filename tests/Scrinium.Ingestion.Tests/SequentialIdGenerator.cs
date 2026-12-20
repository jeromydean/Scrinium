using System.Buffers.Binary;
using Scrinium.Core.Interfaces;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// A fake <see cref="IIdGenerator"/> that returns 00000000-0000-0000-0000-000000000001, then …0002 and
/// so on, so a test can say which id each new row got.
/// </summary>
public sealed class SequentialIdGenerator : IIdGenerator
{
  private long _last;

  /// <summary>How many ids were handed out so far.</summary>
  public long Count => Interlocked.Read(ref _last);

  /// <inheritdoc />
  public Identity NewId() => Expected(Interlocked.Increment(ref _last));

  /// <summary>The id the <paramref name="n"/>th call to <see cref="NewId"/> returns, counted from 1.</summary>
  public static Identity Expected(long n)
  {
    byte[] bytes = new byte[16];
    BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(8), n);
    return Identity.FromGuid(new Guid(bytes, bigEndian: true));
  }
}