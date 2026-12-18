using System.Net;
using System.Text;

namespace Scrinium.Client.Tests;

/// <summary>
/// Records requests (with their form or JSON bodies) and answers each with the next scripted
/// response; no network access. An exception in the script is thrown instead of answering.
/// </summary>
public sealed class ScriptedHttpMessageHandler : HttpMessageHandler
{
  private readonly Queue<object> _script = new();

  public List<(HttpMethod Method, Uri Uri, string? Body)> Requests { get; } = [];

  /// <summary>Queues a JSON response.</summary>
  public ScriptedHttpMessageHandler Respond(HttpStatusCode status, string body)
  {
    _script.Enqueue((status, body));
    return this;
  }

  /// <summary>Queues a failure.</summary>
  public ScriptedHttpMessageHandler Throw(Exception exception)
  {
    _script.Enqueue(exception);
    return this;
  }

  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
    Requests.Add((request.Method, request.RequestUri!, body)); // RequestUri is always set by HttpClient.

    if (_script.Count == 0)
    {
      throw new InvalidOperationException($"No scripted response for {request.Method} {request.RequestUri}.");
    }

    object next = _script.Dequeue();
    if (next is Exception exception)
    {
      throw exception;
    }

    (HttpStatusCode status, string json) = ((HttpStatusCode, string))next;
    return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
  }
}