namespace Scrinium.Infrastructure.Tests;

/// <summary>Fails every request as if nothing answered, with the given exception or a refused connection; no network access.</summary>
public sealed class ThrowingHttpMessageHandler(Exception? exception = null) : HttpMessageHandler
{
  public const string Message = "No connection could be made (test).";

  protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
    throw exception ?? new HttpRequestException(Message);
}