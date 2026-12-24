using System.Net;
using Scrinium.DocumentGenerator.Load;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class DevTokenHandlerTests
{
  private static readonly Uri Address = new("http://api.test/");

  [Theory]
  [InlineData(SampleUploader.User, FixedTokenSource.UserToken)]
  [InlineData(SampleUploader.Admin, FixedTokenSource.AdminToken)]
  public async Task SendAsync_Request_CarriesTheUsersBearerToken(SampleUploader user, string token)
  {
    using (OkHandler inner = new())
    using (HttpClient client = new(new DevTokenHandler(new FixedTokenSource(), user) { InnerHandler = inner }))
    {
      await client.GetAsync(Address, TestContext.Current.CancellationToken);

      Assert.Equal("Bearer " + token, inner.Authorization);
    }
  }

  [Fact]
  public async Task SendAsync_TokenCannotBeRenewed_FailsTheRequest()
  {
    using (OkHandler inner = new())
    using (HttpClient client = new(new DevTokenHandler(new RefusingTokenSource(), SampleUploader.User) { InnerHandler = inner }))
    {
      HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(Address, TestContext.Current.CancellationToken));

      Assert.Equal("Keycloak refused.", exception.Message);
      Assert.Null(inner.Authorization);
    }
  }

  private sealed class RefusingTokenSource : ISeedTokenSource
  {
    public Task<string> GetTokenAsync(SampleUploader uploader, CancellationToken cancellationToken) =>
      Task.FromException<string>(new InvalidOperationException("Keycloak refused."));
  }

  private sealed class OkHandler : HttpMessageHandler
  {
    public string? Authorization { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      Authorization = request.Headers.Authorization?.ToString();
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
  }
}