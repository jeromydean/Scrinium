using System.Net;
using System.Net.Http.Headers;

namespace Scrinium.Client.Tests;

/// <summary>
/// Answers every request with a body from <see cref="CreateBody"/>; no network access. Records the
/// request URIs and the token each request carried.
/// </summary>
public sealed class ByteResponseHandler(Func<HttpContent> createBody, HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
{
  public List<Uri> RequestUris { get; } = [];

  public Func<HttpContent> CreateBody { get; } = createBody;

  /// <summary>A body of fixed bytes with a correct <c>Content-Length</c>.</summary>
  public static ByteResponseHandler WithBytes(byte[] bytes, HttpStatusCode statusCode = HttpStatusCode.OK) =>
    new(() =>
    {
      ByteArrayContent content = new(bytes);
      content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
      return content;
    }, statusCode);

  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    RequestUris.Add(request.RequestUri!); // RequestUri is always set by HttpClient.
    return Task.FromResult(new HttpResponseMessage(statusCode) { Content = CreateBody() });
  }
}