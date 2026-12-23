using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Scrinium.Client.Tests;

/// <summary>
/// Answers every request with a list body and an <c>ETag</c>, or <c>304</c> when the request's <c>If-None-Match</c>
/// matches that tag. Records each request's path and <c>If-None-Match</c>.
/// </summary>
public sealed class ListHttpMessageHandler(string responseBody, string etag, HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
{
  /// <summary>The requests: path and query, and the <c>If-None-Match</c> value (or <c>null</c>).</summary>
  public List<(string PathAndQuery, string? IfNoneMatch)> Requests { get; } = [];

  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    string? ifNoneMatch = request.Headers.TryGetValues("If-None-Match", out IEnumerable<string>? values) ? string.Join(",", values) : null;
    Requests.Add((request.RequestUri!.PathAndQuery, ifNoneMatch)); // RequestUri is always set by HttpClient.
    if (ifNoneMatch == etag)
    {
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
    }

    HttpResponseMessage response = new(statusCode) { Content = new StringContent(responseBody, Encoding.UTF8, "application/json") };
    response.Headers.ETag = new EntityTagHeaderValue(etag);
    return Task.FromResult(response);
  }
}