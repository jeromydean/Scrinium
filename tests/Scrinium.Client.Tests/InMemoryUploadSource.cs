using Scrinium.Client.Uploads;

namespace Scrinium.Client.Tests;

/// <summary>An <see cref="IUploadSource"/> over bytes in memory; no file system.</summary>
public sealed class InMemoryUploadSource(string name, byte[] content, long? length = null) : IUploadSource
{
  public string Name { get; } = name;

  public long Length { get; } = length ?? content.Length;

  /// <summary>How often <see cref="OpenReadAsync"/> was called.</summary>
  public int OpenCount { get; private set; }

  /// <summary>When set, <see cref="OpenReadAsync"/> throws it instead of opening.</summary>
  public Exception? OpenFailure { get; init; }

  public Task<Stream> OpenReadAsync(CancellationToken ct = default)
  {
    OpenCount++;
    return OpenFailure is null
      ? Task.FromResult<Stream>(new MemoryStream(content, writable: false))
      : Task.FromException<Stream>(OpenFailure);
  }
}