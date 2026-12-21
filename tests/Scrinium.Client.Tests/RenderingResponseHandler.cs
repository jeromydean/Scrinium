using System.Net;
using System.Net.Http.Headers;

namespace Scrinium.Client.Tests;

/// <summary>
/// Answers the first <see cref="RenderingAnswers"/> requests with 503 and the given
/// <c>Retry-After</c> (a rendition being rendered, RENDER-1), then every later one with 200 and
/// <see cref="Bytes"/>; no network access. Records when each request arrived.
/// </summary>
public sealed class RenderingResponseHandler(TimeProvider timeProvider, int renderingAnswers, RetryConditionHeaderValue? retryAfter, byte[] bytes) : HttpMessageHandler
{
  public int RenderingAnswers { get; } = renderingAnswers;

  public byte[] Bytes { get; } = bytes;

  public List<DateTimeOffset> RequestTimes { get; } = [];

  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    RequestTimes.Add(timeProvider.GetUtcNow());
    if (RequestTimes.Count <= RenderingAnswers)
    {
      HttpResponseMessage rendering = new(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("""{"detail":"The rendition is being rendered."}""") };
      rendering.Headers.RetryAfter = retryAfter;
      return Task.FromResult(rendering);
    }

    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Bytes) });
  }
}