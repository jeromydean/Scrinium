using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Authentication;

namespace Scrinium.Client.Tests.Authentication;

public class BearerTokenHandlerTests
{
  [Fact]
  public async Task SendAsync_ValidToken_AddsBearerHeader()
  {
    FakeTimeProvider time = new();
    InMemoryTokenStore store = new(time);
    store.Save(new TokenSession("access-123", time.GetUtcNow().AddHours(1), "devuser"));

    HttpRequestMessage request = await SendAsync(CreateSource(store, time));

    Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
    Assert.Equal("access-123", request.Headers.Authorization?.Parameter);
  }

  [Fact]
  public async Task SendAsync_NoToken_AddsNoHeader()
  {
    FakeTimeProvider time = new();

    HttpRequestMessage request = await SendAsync(CreateSource(new InMemoryTokenStore(time), time));

    Assert.Null(request.Headers.Authorization);
  }

  [Fact]
  public async Task SendAsync_ExpiredToken_AddsNoHeader()
  {
    FakeTimeProvider time = new();
    InMemoryTokenStore store = new(time);
    store.Save(new TokenSession("access-123", time.GetUtcNow().AddMinutes(1), "devuser"));
    time.Advance(TimeSpan.FromMinutes(2));

    HttpRequestMessage request = await SendAsync(CreateSource(store, time));

    Assert.Null(request.Headers.Authorization);
  }

  [Fact]
  public async Task SendAsync_SourceRenewsTheToken_SendsTheTokenItReturns()
  {
    Mock<IAccessTokenSource> source = new();
    source.Setup(s => s.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync("access-renewed");

    HttpRequestMessage request = await SendAsync(source.Object);

    Assert.Equal("access-renewed", request.Headers.Authorization?.Parameter);
  }

  [Fact]
  public void Constructor_NullSource_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new BearerTokenHandler(null!)); // null! tests the guard.
  }

  private static AuthenticationService CreateSource(ITokenStore store, TimeProvider time) =>
    new(new Mock<ISignInFlow>().Object, store, new Mock<ITokenClient>().Object, time, NullLogger<AuthenticationService>.Instance);

  private static async Task<HttpRequestMessage> SendAsync(IAccessTokenSource source)
  {
    RecordingHttpMessageHandler inner = new();
    using (HttpClient client = new(new BearerTokenHandler(source) { InnerHandler = inner }))
    using (HttpRequestMessage request = new(HttpMethod.Get, "http://api.test/api/search?limit=1"))
    {
      using (HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken))
      {
        Assert.Single(inner.Requests);
        return request;
      }
    }
  }
}