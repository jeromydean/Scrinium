using System.Buffers.Binary;
using System.Globalization;

namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// Deterministic hashing (SplitMix64) for ids and per-item seeds, so an item can be rebuilt on its own,
/// e.g. one bundle's sheets for an ACL change, without replaying the whole generator.
/// </summary>
public static class StableHash
{
  /// <summary>What a hash is for, so different uses of the same index never collide.</summary>
  public enum Purpose
  {
    /// <summary>A bundle id.</summary>
    Bundle = 1,

    /// <summary>A sheet id.</summary>
    Sheet = 2,

    /// <summary>A sheet's page text.</summary>
    Text = 3,

    /// <summary>A user's subject.</summary>
    User = 4,

    /// <summary>A source file id.</summary>
    SourceFile = 5,

    /// <summary>A user made up for one request.</summary>
    RequestUser = 6,

    /// <summary>A document type id.</summary>
    DocumentType = 7,

    /// <summary>A tag id.</summary>
    Tag = 8,

    /// <summary>An uploader's principal id.</summary>
    Uploader = 9,

    /// <summary>A bundle's production properties (<see cref="BenchProperties"/>).</summary>
    Property = 10,

    /// <summary>A bundle's planted word pair (<see cref="PlantedPairs"/>).</summary>
    Planted = 11,

    /// <summary>Whether a bundle is very long, and how long.</summary>
    LongBundle = 12,
  }

  /// <summary>One SplitMix64 step.</summary>
  public static ulong Mix(ulong value)
  {
    unchecked
    {
      value += 0x9E3779B97F4A7C15UL;
      value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
      value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
      return value ^ (value >> 31);
    }
  }

  /// <summary>Hashes a seed, a purpose and up to two indexes.</summary>
  public static ulong Of(int seed, Purpose purpose, long index, long subIndex = 0)
  {
    unchecked
    {
      ulong h = Mix((ulong)(uint)seed ^ ((ulong)purpose << 32));
      h = Mix(h ^ (ulong)index);
      return Mix(h ^ (ulong)subIndex);
    }
  }

  /// <summary>A non-negative <see cref="int"/> seed for <see cref="Random"/>.</summary>
  public static int SeedFor(int seed, Purpose purpose, long index, long subIndex = 0) =>
    (int)(Of(seed, purpose, index, subIndex) & int.MaxValue);

  /// <summary>A uniform draw from 0 (inclusive) to 1 (exclusive).</summary>
  public static double Draw(int seed, Purpose purpose, long index, long subIndex = 0) =>
    (Of(seed, purpose, index, subIndex) >> 11) * (1.0 / (1UL << 53));

  /// <summary>32 lowercase hex digits.</summary>
  public static string Hex(int seed, Purpose purpose, long index, long subIndex = 0) =>
    Of(seed, purpose, index, subIndex).ToString("x16", CultureInfo.InvariantCulture)
    + Of(seed, purpose, index, subIndex + 1).ToString("x16", CultureInfo.InvariantCulture);

  /// <summary>
  /// A UUIDv7-shaped id: <paramref name="unixMilliseconds"/> in the first 48 bits like the real ids
  /// (ISSUE-5), so the index sees time-ordered ids, and hash bits in the rest.
  /// </summary>
  public static Guid Uuid7(int seed, Purpose purpose, long index, long subIndex, long unixMilliseconds)
  {
    Span<byte> bytes = stackalloc byte[16];
    BinaryPrimitives.WriteUInt64BigEndian(bytes[8..], Of(seed, purpose, index, subIndex));
    BinaryPrimitives.WriteUInt64BigEndian(bytes, ((ulong)unixMilliseconds << 16) | (Of(seed, purpose, index, subIndex + 1) & 0xFFFF));
    bytes[6] = (byte)(0x70 | (bytes[6] & 0x0F));
    bytes[8] = (byte)(0x80 | (bytes[8] & 0x3F));
    return new Guid(bytes, bigEndian: true);
  }
}