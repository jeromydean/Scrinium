using System.Net;
using System.Text;
using Scrinium.Core.Ingestion;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Tests;

/// <summary>A fake Gotenberg: records requests, answers with one canned response; no network access.</summary>
public sealed class FakeGotenberg : IDisposable
{
  private readonly Handler _handler = new();

  public List<Request> Requests => _handler.Requests;

  public bool LastTokenWasCancelled => _handler.LastTokenWasCancelled;

  /// <summary>A request as the converter sent it.</summary>
  public sealed record Request(HttpMethod Method, Uri Uri, string? ContentType, byte[] Body, bool RetryDisabled)
  {
    public string BodyText => Encoding.Latin1.GetString(Body);
  }

  public HttpClient CreateClient() => new(_handler, disposeHandler: false) { BaseAddress = new Uri("http://gotenberg.test/") };

  public void Answer(HttpStatusCode status, byte[] body) =>
    _handler.Respond = () => new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };

  /// <summary>Answers 200 with a Content-Length header of <paramref name="length"/> and a short body.</summary>
  public void AnswerWithLength(long length) =>
    _handler.Respond = () =>
    {
      ByteArrayContent content = new(Encoding.ASCII.GetBytes("%PDF-"));
      content.Headers.ContentLength = length;
      return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    };

  /// <summary>Answers 200 with a PDF that never ends (no Content-Length), longer than the cap.</summary>
  public void AnswerWithEndlessPdf() =>
    _handler.Respond = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new EndlessPdfStream()) };

  public void Fail(Exception exception) => _handler.Failure = exception;

  public void Dispose() => _handler.Dispose();

  private sealed class Handler : HttpMessageHandler
  {
    public List<Request> Requests { get; } = [];

    public Func<HttpResponseMessage> Respond { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK);

    public Exception? Failure { get; set; }

    public bool LastTokenWasCancelled { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      LastTokenWasCancelled = cancellationToken.IsCancellationRequested;
      cancellationToken.ThrowIfCancellationRequested();
      byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
      Requests.Add(new Request(request.Method, request.RequestUri!, request.Content?.Headers.ContentType?.ToString(), body, HttpResilience.IsRetryDisabled(request))); // RequestUri is always set by HttpClient.
      if (Failure is not null)
      {
        throw Failure;
      }

      return Respond();
    }
  }

  // Not seekable, so StreamContent sends no Content-Length. Starts like a PDF, then zeros, for more than the cap.
  private sealed class EndlessPdfStream : Stream
  {
    private static readonly byte[] Start = Encoding.ASCII.GetBytes("%PDF-1.7\n");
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

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
      long remaining = ConversionLimits.MaxOutputBytes + 1_000_000 - _position;
      int count = (int)Math.Min(buffer.Length, remaining);
      for (int i = 0; i < count; i++)
      {
        long at = _position + i;
        buffer[i] = at < Start.Length ? Start[at] : (byte)0;
      }

      _position += count;
      return count;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
  }
}