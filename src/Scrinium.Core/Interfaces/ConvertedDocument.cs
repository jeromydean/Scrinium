namespace Scrinium.Core.Interfaces;

/// <summary>
/// The PDF a conversion produced, held in a temporary file so a large result is never one
/// <c>byte[]</c>. Dispose it when the PDF is stored: that closes and deletes the file.
/// </summary>
public sealed class ConvertedDocument : IDisposable
{
  private readonly Stream _content;

  /// <summary>Creates the holder.</summary>
  /// <param name="content">A readable, seekable stream of the PDF, positioned at its start. Owned by this object.</param>
  /// <exception cref="ArgumentNullException"><paramref name="content"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="content"/> can't be read or sought.</exception>
  public ConvertedDocument(Stream content)
  {
    ArgumentNullException.ThrowIfNull(content);
    if (!content.CanRead || !content.CanSeek)
    {
      throw new ArgumentException("The content must be readable and seekable.", nameof(content));
    }

    _content = content;
  }

  /// <summary>The PDF's bytes. Valid until this object is disposed; rewind it with <see cref="Stream.Seek(long, SeekOrigin)"/> to read it again.</summary>
  public Stream Content => _content;

  /// <summary>The PDF's size in bytes.</summary>
  public long Length => _content.Length;

  /// <inheritdoc />
  public void Dispose() => _content.Dispose();
}