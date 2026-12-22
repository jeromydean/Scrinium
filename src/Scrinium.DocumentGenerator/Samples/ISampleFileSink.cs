namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The folder an export writes to (<see cref="SampleExporter"/>). Paths are relative, with <c>/</c> between folders.
/// The real sink writes to disk; tests use an in-memory one.
/// </summary>
public interface ISampleFileSink
{
  /// <summary>The names of the files and folders directly in the folder; empty when it doesn't exist.</summary>
  IReadOnlyList<string> TopLevelEntries();

  /// <summary>The size of a file, or <c>null</c> when it doesn't exist.</summary>
  long? Length(string path);

  /// <summary>Reads a file, or gives <c>null</c> when it doesn't exist.</summary>
  Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken);

  /// <summary>Writes a file, creating its folders and replacing an existing file.</summary>
  Task WriteAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken);

  /// <summary>Adds to the end of a file, creating it when it doesn't exist.</summary>
  Task AppendAsync(string path, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken);

  /// <summary>Deletes a file, or a folder with everything in it; nothing happens when it doesn't exist.</summary>
  void Delete(string path);
}