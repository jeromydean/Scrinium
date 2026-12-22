namespace Scrinium.DocumentGenerator.Samples;

/// <summary>An <see cref="ISampleFileSink"/> over a folder on disk.</summary>
public sealed class FileSampleFileSink : ISampleFileSink
{
  private readonly string _root;

  /// <summary>Writes into <paramref name="root"/>, which is created when needed.</summary>
  public FileSampleFileSink(string root)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(root);
    _root = Path.GetFullPath(root);
  }

  /// <inheritdoc />
  public IReadOnlyList<string> TopLevelEntries() =>
    Directory.Exists(_root) ? [.. Directory.EnumerateFileSystemEntries(_root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)] : [];

  /// <inheritdoc />
  public long? Length(string path)
  {
    FileInfo file = new(Full(path));
    return file.Exists ? file.Length : null;
  }

  /// <inheritdoc />
  public async Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken)
  {
    string full = Full(path);
    return File.Exists(full) ? await File.ReadAllBytesAsync(full, cancellationToken) : null;
  }

  /// <inheritdoc />
  public async Task WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
  {
    string full = Full(path);
    Directory.CreateDirectory(Path.GetDirectoryName(full) ?? _root);
    await using (FileStream stream = new(full, FileMode.Create, FileAccess.Write, FileShare.None))
    {
      await stream.WriteAsync(bytes, cancellationToken);
    }
  }

  /// <inheritdoc />
  public async Task AppendAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
  {
    string full = Full(path);
    Directory.CreateDirectory(Path.GetDirectoryName(full) ?? _root);
    await using (FileStream stream = new(full, FileMode.Append, FileAccess.Write, FileShare.Read))
    {
      await stream.WriteAsync(bytes, cancellationToken);
    }
  }

  /// <inheritdoc />
  public void Delete(string path)
  {
    string full = Full(path);
    if (Directory.Exists(full))
    {
      Directory.Delete(full, recursive: true);
    }
    else if (File.Exists(full))
    {
      File.Delete(full);
    }
  }

  // A path inside the root; a path that would leave it is refused.
  private string Full(string path)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(path);
    string full = Path.GetFullPath(Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar)));
    string prefix = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
    if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
    {
      throw new ArgumentException("The path leaves the export folder.", nameof(path));
    }

    return full;
  }
}