using System.Net;
using System.Text;
using Scrinium.Infrastructure.Http;

namespace Scrinium.Infrastructure.Tests;

/// <summary>
/// A fake Tika server: records requests and answers with the queued responses (<see cref="Next"/>), then with one canned
/// response (<see cref="Answer"/>); no network access.
/// </summary>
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

  /// <summary>Queues one response, sent before the canned one, optionally with a <c>Retry-After</c>.</summary>
  public void Next(HttpStatusCode status, string body = "", string? retryAfter = null) =>
    _handler.Queued.Enqueue(() =>
    {
      HttpResponseMessage response = new(status) { Content = new StringContent(body, Encoding.UTF8) };
      if (retryAfter is not null)
      {
        response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
      }

      return response;
    });

  /// <summary>Makes every request throw instead of being answered.</summary>
  public void Fail(Exception exception) => _handler.Respond = () => throw exception;

  public void Dispose() => _handler.Dispose();

  private sealed class Handler : HttpMessageHandler
  {
    public List<Request> Requests { get; } = [];

    public Queue<Func<HttpResponseMessage>> Queued { get; } = new();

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
      return Queued.TryDequeue(out Func<HttpResponseMessage>? queued) ? queued() : Respond();
    }
  }
}