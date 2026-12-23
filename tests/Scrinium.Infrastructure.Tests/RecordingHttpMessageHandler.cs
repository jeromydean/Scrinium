using System.Net;
using System.Text;

namespace Scrinium.Infrastructure.Tests;

/// <summary>
/// Records requests and returns canned responses; no network access. Each request takes the next body
/// from <see cref="ResponseBodies"/>, or the constructor's body once the queue is empty, and the next status
/// from <see cref="ResponseStatuses"/>, or the constructor's status once that queue is empty.
/// </summary>
public sealed class RecordingHttpMessageHandler(string responseBody = "{}", HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
{
  public List<(HttpMethod Method, Uri Uri, string? Body)> Requests { get; } = [];

  public Queue<string> ResponseBodies { get; } = new();

  public Queue<HttpStatusCode> ResponseStatuses { get; } = new();

  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
    Requests.Add((request.Method, request.RequestUri!, body)); // RequestUri is always set by HttpClient.

    return new HttpResponseMessage(ResponseStatuses.Count > 0 ? ResponseStatuses.Dequeue() : statusCode)
    {
      Content = new StringContent(ResponseBodies.Count > 0 ? ResponseBodies.Dequeue() : responseBody, Encoding.UTF8, "application/json"),
    };
  }
}