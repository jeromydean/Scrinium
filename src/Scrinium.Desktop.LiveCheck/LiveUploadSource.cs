using Scrinium.Client.Uploads;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>A file held in memory, handed to the window's upload list as if it had been picked.</summary>
public sealed class LiveUploadSource : IUploadSource
{
  private readonly byte[] _content;

  /// <param name="name">The file's name.</param>
  /// <param name="content">The file's bytes.</param>
  public LiveUploadSource(string name, byte[] content)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    ArgumentNullException.ThrowIfNull(content);
    Name = name;
    _content = content;
  }

  /// <inheritdoc />
  public string Name { get; }

  /// <inheritdoc />
  public long Length => _content.Length;

  /// <inheritdoc />
  public Task<Stream> OpenReadAsync(CancellationToken ct = default) => Task.FromResult<Stream>(new MemoryStream(_content, writable: false));
}