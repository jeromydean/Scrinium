using System.Buffers.Binary;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Outbox;

/// <summary>
/// Turns entity ids into PostgreSQL advisory lock keys. The key is a stable 64-bit hash of the GUID's
/// bytes (the same on every machine and run, unlike <see cref="object.GetHashCode"/>). Two ids that hash
/// alike only make Workers take turns when they needn't, which is harmless.
/// </summary>
public static class IndexWriteLockKeys
{
  /// <summary>Returns the lock key of <paramref name="id"/>: the two halves of its bytes XORed together.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> is null.</exception>
  public static long For(Identity id)
  {
    ArgumentNullException.ThrowIfNull(id);

    Span<byte> bytes = stackalloc byte[16];
    if (!id.Value.TryWriteBytes(bytes))
    {
      throw new InvalidOperationException("A GUID always fits in 16 bytes.");
    }

    return BinaryPrimitives.ReadInt64LittleEndian(bytes[..8]) ^ BinaryPrimitives.ReadInt64LittleEndian(bytes[8..]);
  }

  /// <summary>
  /// Returns the distinct keys of <paramref name="ids"/> in ascending order. Every holder takes its keys in
  /// this order, so two holders with overlapping keys wait for each other instead of deadlocking.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="ids"/> is null.</exception>
  public static IReadOnlyList<long> InLockOrder(IEnumerable<Identity> ids)
  {
    ArgumentNullException.ThrowIfNull(ids);
    return ids.Select(For).Distinct().Order().ToList();
  }
}