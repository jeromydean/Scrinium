using System.Net;
using System.Text;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Tests;

/// <summary>A fake Tika server: records requests, answers with one canned response; no network access.</summary>
public sealed class FakeTika : IDisposable
{
  private readonly Handler _handler = new();

  public List<Request> Requests => _handler.Requests;

  /// <summary>A request as the extractor sent it.</summary>
  public sealed record Request(
    HttpMethod Method,
    Uri Uri,
    string? ContentType,
    string? ContentDisposition,
    IReadOnlyDictionary<string, string> Headers,
    byte[] Body,
    bool RetryDisabled);

  public HttpClient CreateClient() => new(_handler, disposeHandler: false) { BaseAddress = new Uri("http://tika.test/") };

  public void Answer(HttpStatusCode status, string body) =>
    _handler.Respond = () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8) };

  public void Dispose() => _handler.Dispose();

  private sealed class Handler : HttpMessageHandler
  {
    public List<Request> Requests { get; } = [];

    public Func<HttpResponseMessage> Respond { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      cancellationToken.ThrowIfCancellationRequested();
      byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
      Dictionary<string, string> headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
      Requests.Add(new Request(
        request.Method,
        request.RequestUri!, // Always set by HttpClient.
        request.Content?.Headers.ContentType?.ToString(),
        request.Content?.Headers.ContentDisposition?.ToString(),
        headers,
        body,
        HttpResilience.IsRetryDisabled(request)));
      return Respond();
    }
  }
}