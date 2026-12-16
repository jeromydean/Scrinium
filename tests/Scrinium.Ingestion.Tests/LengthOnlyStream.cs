namespace Scrinium.Ingestion.Tests;

/// <summary>A seekable stream that reports a length without allocating it.</summary>
public sealed class LengthOnlyStream(long length) : Stream
{
  public override bool CanRead => true;
  public override bool CanSeek => true;
  public override bool CanWrite => false;
  public override long Length => length;
  public override long Position { get; set; }

  public override void Flush()
  {
  }

  public override int Read(byte[] buffer, int offset, int count) => 0;

  public override long Seek(long offset, SeekOrigin origin) => Position = offset;

  public override void SetLength(long value) => throw new NotSupportedException();

  public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}