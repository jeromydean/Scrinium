using Microsoft.Extensions.Time.Testing;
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

    HttpRequestMessage request = await SendAsync(store);

    Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
    Assert.Equal("access-123", request.Headers.Authorization?.Parameter);
  }

  [Fact]
  public async Task SendAsync_NoToken_AddsNoHeader()
  {
    HttpRequestMessage request = await SendAsync(new InMemoryTokenStore(new FakeTimeProvider()));

    Assert.Null(request.Headers.Authorization);
  }

  [Fact]
  public async Task SendAsync_ExpiredToken_AddsNoHeader()
  {
    FakeTimeProvider time = new();
    InMemoryTokenStore store = new(time);
    store.Save(new TokenSession("access-123", time.GetUtcNow().AddMinutes(1), "devuser"));
    time.Advance(TimeSpan.FromMinutes(2));

    HttpRequestMessage request = await SendAsync(store);

    Assert.Null(request.Headers.Authorization);
  }

  [Fact]
  public void Constructor_NullStore_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new BearerTokenHandler(null!)); // null! tests the guard.
  }

  private static async Task<HttpRequestMessage> SendAsync(ITokenStore store)
  {
    RecordingHttpMessageHandler inner = new();
    using (HttpClient client = new(new BearerTokenHandler(store) { InnerHandler = inner }))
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