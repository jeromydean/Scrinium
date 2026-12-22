using System.Collections.Concurrent;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// Blob storage in memory, so a test can upload a file and let the pipeline read it back. Uploaded keys
/// are <c>blob-1</c>, <c>blob-2</c>, …. Every PUT, open and delete is recorded in order; safe for concurrent use.
/// </summary>
public sealed class InMemoryStorage : IStorageService
{
  private readonly ConcurrentDictionary<string, (byte[] Content, string ContentType)> _blobs = new(StringComparer.Ordinal);
  private readonly Lock _gate = new();
  private int _uploads;

  /// <summary>Thrown by the next PUTs, one per PUT, until the queue is empty.</summary>
  public Queue<Exception> PutFailures { get; } = new();

  /// <summary>Every <see cref="PutBlobAsync"/> call: key and content type.</summary>
  public List<(string Key, string ContentType)> Puts { get; } = [];

  /// <summary>Every <see cref="OpenBlobAsync"/> call: the key.</summary>
  public List<string> Opens { get; } = [];

  /// <summary>Every <see cref="DeleteBlobAsync"/> call.</summary>
  public List<string> Deletes { get; } = [];

  /// <summary>How many times <see cref="UploadBlobAsync"/> was called.</summary>
  public int Uploads => _uploads;

  /// <summary>The keys of the blobs stored now.</summary>
  public IReadOnlyCollection<string> Keys => _blobs.Keys.ToList();

  public async Task<string> UploadBlobAsync(Stream stream, string contentType, CancellationToken ct = default)
  {
    string key = "blob-" + Interlocked.Increment(ref _uploads);
    _blobs[key] = (await ReadAllAsync(stream, ct), contentType);
    return key;
  }

  public async Task PutBlobAsync(string blobKey, Stream stream, string contentType, CancellationToken ct = default)
  {
    Exception? failure;
    lock (_gate)
    {
      Puts.Add((blobKey, contentType));
      PutFailures.TryDequeue(out failure);
    }

    if (failure is not null)
    {
      throw failure;
    }

    _blobs[blobKey] = (await ReadAllAsync(stream, ct), contentType);
  }

  public Task<StoredBlob?> OpenBlobAsync(string blobKey, CancellationToken ct = default)
  {
    lock (_gate)
    {
      Opens.Add(blobKey);
    }

    StoredBlob? blob = _blobs.TryGetValue(blobKey, out (byte[] Content, string ContentType) stored)
      ? new StoredBlob(new MemoryStream(stored.Content, writable: false), stored.ContentType, stored.Content.Length)
      : null;
    return Task.FromResult(blob);
  }

  public Task DeleteBlobAsync(string blobKey, CancellationToken ct = default)
  {
    lock (_gate)
    {
      Deletes.Add(blobKey);
    }

    _blobs.TryRemove(blobKey, out _);
    return Task.CompletedTask;
  }

  public Task<bool> BlobExistsAsync(string blobKey, CancellationToken ct = default) => Task.FromResult(_blobs.ContainsKey(blobKey));

  /// <summary>Removes a blob without recording it, as if storage lost it.</summary>
  public void Lose(string blobKey) => _blobs.TryRemove(blobKey, out _);

  private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
  {
    using (MemoryStream copy = new())
    {
      await stream.CopyToAsync(copy, ct);
      return copy.ToArray();
    }
  }
}