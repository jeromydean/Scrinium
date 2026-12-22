using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class DevTokenProviderTests : IDisposable
{
  private static readonly Uri TokenUrl = new("http://keycloak.test/token");
  private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

  private readonly FakeTimeProvider _time = new(Now);
  private readonly TokenEndpoint _endpoint = new();
  private readonly HttpClient _http;

  public DevTokenProviderTests()
  {
    _http = new HttpClient(_endpoint);
  }

  [Fact]
  public async Task GetTokenAsync_TokenFarFromExpiry_IsUsedAsItIs()
  {
    string token = Jwt(Now.AddMinutes(10));
    using (DevTokenProvider provider = Provider(new DevCredential(token, "refresh-1")))
    {
      Assert.Equal(token, await provider.GetTokenAsync(SampleUploader.User, TestContext.Current.CancellationToken));
      Assert.Empty(_endpoint.Requests);
    }
  }

  [Fact]
  public async Task GetTokenAsync_TokenNearExpiry_IsRefreshedBeforeTheNextRequest()
  {
    string renewed = Jwt(Now.AddMinutes(15));
    _endpoint.Next = renewed;
    using (DevTokenProvider provider = Provider(new DevCredential(Jwt(Now.AddMinutes(5)), "refresh-1")))
    {
      _time.Advance(TimeSpan.FromMinutes(4.5));

      string token = await provider.GetTokenAsync(SampleUploader.User, TestContext.Current.CancellationToken);

      Assert.Equal(renewed, token);
      string form = Assert.Single(_endpoint.Requests);
      Assert.Contains("grant_type=refresh_token", form, StringComparison.Ordinal);
      Assert.Contains("client_id=scrinium-dev", form, StringComparison.Ordinal);
      Assert.Contains("refresh_token=refresh-1", form, StringComparison.Ordinal);
      Assert.Equal(renewed, await provider.GetTokenAsync(SampleUploader.User, TestContext.Current.CancellationToken));
      Assert.Single(_endpoint.Requests);
    }
  }

  [Fact]
  public async Task GetTokenAsync_NoRefreshToken_KeepsTheTokenPastExpiry()
  {
    string token = Jwt(Now.AddMinutes(1));
    using (DevTokenProvider provider = Provider(new DevCredential(token)))
    {
      _time.Advance(TimeSpan.FromMinutes(5));

      Assert.Equal(token, await provider.GetTokenAsync(SampleUploader.User, TestContext.Current.CancellationToken));
      Assert.Empty(_endpoint.Requests);
    }
  }

  [Fact]
  public async Task GetTokenAsync_RefreshRefused_ThrowsInvalidOperationException()
  {
    _endpoint.Status = HttpStatusCode.BadRequest;
    using (DevTokenProvider provider = Provider(new DevCredential(Jwt(Now), "refresh-1")))
    {
      await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetTokenAsync(SampleUploader.User, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task GetTokenAsync_UserWithoutToken_ThrowsInvalidOperationException()
  {
    using (DevTokenProvider provider = Provider(new DevCredential(Jwt(Now.AddHours(1)))))
    {
      await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetTokenAsync(SampleUploader.Admin, TestContext.Current.CancellationToken));
    }
  }

  [Theory]
  [InlineData("not-a-jwt")]
  [InlineData("a.!!!.c")]
  [InlineData("a.e30.c")]
  public void ExpiresAt_UnreadableToken_IsNull(string jwt)
  {
    Assert.Null(DevTokenProvider.ExpiresAt(jwt));
  }

  [Fact]
  public void ExpiresAt_Jwt_IsItsExpClaim()
  {
    Assert.Equal(Now.AddMinutes(5), DevTokenProvider.ExpiresAt(Jwt(Now.AddMinutes(5))));
  }

  public void Dispose()
  {
    _http.Dispose();
    _endpoint.Dispose();
  }

  private DevTokenProvider Provider(DevCredential user) =>
    new(_http, TokenUrl, _time, new Dictionary<SampleUploader, DevCredential> { [SampleUploader.User] = user });

  // An unsigned JWT with only an exp claim; the seeder reads the expiry and never checks the signature.
  private static string Jwt(DateTimeOffset expires)
  {
    byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new { exp = expires.ToUnixTimeSeconds() });
    return "e30." + Convert.ToBase64String(payload).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".sig";
  }

  private sealed class TokenEndpoint : HttpMessageHandler
  {
    public List<string> Requests { get; } = [];

    public string Next { get; set; } = "e30.e30.sig";

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
      Requests.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
      byte[] body = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["access_token"] = Next, ["refresh_token"] = "refresh-2" });
      return new HttpResponseMessage(Status) { Content = new ByteArrayContent(body) { Headers = { { "Content-Type", "application/json" } } } };
    }
  }
}