namespace Scrinium.Client.Tests;

/// <summary>Fails every request with the given exception; no network access.</summary>
public sealed class ThrowingHttpMessageHandler(Exception exception) : HttpMessageHandler
{
  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
  {
    return Task.FromException<HttpResponseMessage>(exception);
  }
}