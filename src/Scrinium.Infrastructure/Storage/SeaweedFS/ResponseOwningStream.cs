namespace Scrinium.Infrastructure.Storage.SeaweedFS;

/// <summary>
/// A read-only view of an HTTP response body that disposes the response when it is disposed, so the
/// reader of a streamed blob releases the connection by disposing the stream alone.
/// </summary>
internal sealed class ResponseOwningStream : Stream
{
  private readonly Stream _inner;
  private readonly HttpResponseMessage _response;

  public ResponseOwningStream(Stream inner, HttpResponseMessage response)
  {
    ArgumentNullException.ThrowIfNull(inner);
    ArgumentNullException.ThrowIfNull(response);
    _inner = inner;
    _response = response;
  }

  public override bool CanRead => _inner.CanRead;

  public override bool CanSeek => false;

  public override bool CanWrite => false;

  public override long Length => throw new NotSupportedException();

  public override long Position
  {
    get => throw new NotSupportedException();
    set => throw new NotSupportedException();
  }

  public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

  public override int Read(Span<byte> buffer) => _inner.Read(buffer);

  public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
    _inner.ReadAsync(buffer, offset, count, cancellationToken);

  public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
    _inner.ReadAsync(buffer, cancellationToken);

  public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
    _inner.CopyToAsync(destination, bufferSize, cancellationToken);

  public override void Flush()
  {
  }

  public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

  public override void SetLength(long value) => throw new NotSupportedException();

  public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      _inner.Dispose();
      _response.Dispose();
    }

    base.Dispose(disposing);
  }

  public override async ValueTask DisposeAsync()
  {
    await _inner.DisposeAsync();
    _response.Dispose();
    await base.DisposeAsync();
  }
}