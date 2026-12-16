using System.Net;
using System.Text;

namespace Scrinium.Infrastructure.Tests;

/// <summary>Records requests and returns a canned response; no network access.</summary>
public sealed class RecordingHttpMessageHandler(string responseBody = "{}", HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
{
  public List<(HttpMethod Method, Uri Uri, string? Body)> Requests { get; } = [];

  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
    Requests.Add((request.Method, request.RequestUri!, body)); // RequestUri is always set by HttpClient.

    return new HttpResponseMessage(statusCode)
    {
      Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
    };
  }
}