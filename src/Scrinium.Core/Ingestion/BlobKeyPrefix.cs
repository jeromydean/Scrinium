using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Builds the prefix that every blob of one source file shares: <c>files/{shard}/{id}/</c> (STOR-1). Grouping by file
/// lets a whole source file be listed or deleted by prefix, and the shard keeps any one directory small on stores that
/// keep keys as paths (SeaweedFS).
/// </summary>
public static class BlobKeyPrefix
{
  private const string Root = "files";
  private const int ShardLength = 2;

  /// <summary>Returns the key prefix of a source file, ending with <c>/</c>, e.g. <c>files/7c/0193…7c/</c>.</summary>
  /// <remarks>
  /// The shard is the id's last two hex digits: random bits of a UUIDv7, so the 256 shards fill evenly. Its first
  /// digits are a timestamp, which would put all new files in the same shard.
  /// </remarks>
  /// <param name="sourceFileId">The source file.</param>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> is null.</exception>
  public static string For(Identity sourceFileId)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);

    string id = sourceFileId.Value.ToString("N");
    return string.Join('/', Root, id[^ShardLength..], id, string.Empty);
  }
}