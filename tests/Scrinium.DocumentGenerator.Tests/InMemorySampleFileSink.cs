using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

/// <summary>An export folder in memory, counting the files written.</summary>
public sealed class InMemorySampleFileSink : ISampleFileSink
{
  private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);

  /// <summary>The files, by path.</summary>
  public IReadOnlyDictionary<string, byte[]> Files => _files;

  /// <summary>Paths written (or appended to), in order.</summary>
  public List<string> Writes { get; } = [];

  /// <summary>Puts a file in the folder without counting it as a write.</summary>
  public void Put(string path, byte[] bytes) => _files[path] = bytes;

  /// <inheritdoc />
  public IReadOnlyList<string> TopLevelEntries() => [.. _files.Keys.Select(p => p.Split('/')[0]).Distinct().Order(StringComparer.Ordinal)];

  /// <inheritdoc />
  public long? Length(string path) => _files.TryGetValue(path, out byte[]? bytes) ? bytes.Length : null;

  /// <inheritdoc />
  public Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken) =>
    Task.FromResult(_files.TryGetValue(path, out byte[]? bytes) ? bytes : null);

  /// <inheritdoc />
  public Task WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
  {
    Writes.Add(path);
    _files[path] = bytes.ToArray();
    return Task.CompletedTask;
  }

  /// <inheritdoc />
  public Task AppendAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
  {
    Writes.Add(path);
    _files[path] = [.. _files.GetValueOrDefault(path, []), .. bytes.ToArray()];
    return Task.CompletedTask;
  }

  /// <inheritdoc />
  public void Delete(string path)
  {
    foreach (string key in _files.Keys.Where(k => k == path || k.StartsWith(path + "/", StringComparison.Ordinal)).ToList())
    {
      _files.Remove(key);
    }
  }
}