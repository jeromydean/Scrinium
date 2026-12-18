using System.Net;
using System.Text;

namespace Scrinium.Client.Tests;

/// <summary>
/// Records requests and returns canned responses; no network access. Each request takes the next body
/// from <see cref="ResponseBodies"/>, or the constructor's body once the queue is empty.
/// </summary>
public sealed class RecordingHttpMessageHandler(string responseBody = "{}", HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
{
  public List<(HttpMethod Method, Uri Uri, string? Body)> Requests { get; } = [];

  /// <summary>The parts of each multipart request, in order, with their own content headers.</summary>
  public List<IReadOnlyList<RecordedPart>> MultipartRequests { get; } = [];

  public Queue<string> ResponseBodies { get; } = new();

  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    string? body = null;
    if (request.Content is MultipartContent multipart)
    {
      // Each part is read once; the parts' streams can't always be read a second time.
      List<RecordedPart> parts = [];
      foreach (HttpContent part in multipart)
      {
        parts.Add(new RecordedPart(part.Headers, await part.ReadAsStringAsync(cancellationToken)));
      }

      MultipartRequests.Add(parts);
    }
    else if (request.Content is not null)
    {
      body = await request.Content.ReadAsStringAsync(cancellationToken);
    }

    Requests.Add((request.Method, request.RequestUri!, body)); // RequestUri is always set by HttpClient.

    return new HttpResponseMessage(statusCode)
    {
      Content = new StringContent(ResponseBodies.Count > 0 ? ResponseBodies.Dequeue() : responseBody, Encoding.UTF8, "application/json"),
    };
  }
}