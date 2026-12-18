namespace Scrinium.Client.Tests;

/// <summary>A read-only stream of <paramref name="length"/> zero bytes that holds no buffer.</summary>
public sealed class ZeroStream(long length) : Stream
{
  private long _position;

  public override bool CanRead => true;

  public override bool CanSeek => false;

  public override bool CanWrite => false;

  public override long Length => throw new NotSupportedException();

  public override long Position
  {
    get => throw new NotSupportedException();
    set => throw new NotSupportedException();
  }

  public override int Read(byte[] buffer, int offset, int count)
  {
    int read = (int)Math.Min(count, length - _position);
    Array.Clear(buffer, offset, read);
    _position += read;
    return read;
  }

  public override void Flush()
  {
  }

  public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

  public override void SetLength(long value) => throw new NotSupportedException();

  public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}