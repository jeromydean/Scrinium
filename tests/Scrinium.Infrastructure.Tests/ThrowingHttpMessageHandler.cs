namespace Scrinium.Infrastructure.Tests;

/// <summary>Fails every request as if nothing answered; no network access.</summary>
public sealed class ThrowingHttpMessageHandler : HttpMessageHandler
{
  public const string Message = "No connection could be made (test).";

  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
    throw new HttpRequestException(Message);
}