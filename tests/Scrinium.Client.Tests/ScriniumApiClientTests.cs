using System.Net;

namespace Scrinium.Client.Tests;

public class ScriniumApiClientTests
{
  private static readonly Uri Api = new("http://api.test/");

  [Theory]
  [InlineData(HttpStatusCode.OK, ApiStatus.Reachable)]
  [InlineData(HttpStatusCode.Unauthorized, ApiStatus.SignInRequired)]
  [InlineData(HttpStatusCode.Forbidden, ApiStatus.Error)]
  [InlineData(HttpStatusCode.InternalServerError, ApiStatus.Error)]
  public async Task ProbeAsync_StatusCode_MapsToApiStatus(HttpStatusCode statusCode, ApiStatus expected)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(statusCode: statusCode));

    Assert.Equal(expected, await client.ProbeAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProbeAsync_Always_GetsOneSearchResultFromTheBaseAddress()
  {
    RecordingHttpMessageHandler handler = new(statusCode: HttpStatusCode.Unauthorized);

    await CreateClient(handler).ProbeAsync(TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("http://api.test/api/search?limit=1", uri.ToString());
  }

  [Fact]
  public async Task ProbeAsync_ConnectionFails_ReturnsUnreachable()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new HttpRequestException("connection refused")));

    Assert.Equal(ApiStatus.Unreachable, await client.ProbeAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProbeAsync_Timeout_ReturnsUnreachable()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("timed out")));

    Assert.Equal(ApiStatus.Unreachable, await client.ProbeAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProbeAsync_CallerCancels_ThrowsOperationCanceledException()
  {
    // A real handler throws TaskCanceledException when the token is cancelled; unlike a timeout,
    // the caller's own cancellation must not be reported as Unreachable.
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new TaskCanceledException("cancelled")));
    using (CancellationTokenSource cts = new())
    {
      await cts.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ProbeAsync(cts.Token));
    }
  }

  [Fact]
  public void Constructor_NullHttpClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new ScriniumApiClient(null!)); // null! tests the guard.
  }

  private static ScriniumApiClient CreateClient(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api });
}