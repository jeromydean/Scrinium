using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Scrinium.API.Tests;

// SEC-3 token validation through the real pipeline: the policy scheme picks the provider by iss, the
// provider's scheme checks algorithm, lifetime and audience, and TokenRules runs on the validated token.
public sealed class ProviderAuthenticationTests : IClassFixture<ScriniumApiFactory>
{
  private const string Path = "/api/uploads";

  private readonly ScriniumApiFactory _factory;

  public ProviderAuthenticationTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task Get_Rs256TokenFromTheProvider_Returns200()
  {
    HttpResponseMessage response = await GetAsync(TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()));

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
  }

  [Fact]
  public async Task Get_Es256TokenFromTheProvider_Returns200()
  {
    string token = TestTokens.Create(_factory.EcSigningKey, TestTokens.DevUserClaims(), algorithm: SecurityAlgorithms.EcdsaSha256);

    HttpResponseMessage response = await GetAsync(token);

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
  }

  [Fact]
  public async Task Get_UnknownIssuer_Returns401SayingSo()
  {
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims(), issuer: TestTokens.UnknownIssuer);

    HttpResponseMessage response = await GetAsync(token);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    string expected = """
      Bearer error="invalid_token", error_description="unknown issuer"
      """;
    Assert.Equal(expected, Assert.Single(response.Headers.WwwAuthenticate).ToString());
  }

  [Fact]
  public async Task Get_Rs384SignedWithTheTrustedKey_Returns401()
  {
    // The signature is good; only the algorithm is outside RS256 and ES256.
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims(), algorithm: SecurityAlgorithms.RsaSha384);

    HttpResponseMessage response = await GetAsync(token);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Get_Hs256Token_Returns401()
  {
    SymmetricSecurityKey key = new(RandomNumberGenerator.GetBytes(32));
    string token = TestTokens.Create(key, TestTokens.DevUserClaims(), algorithm: SecurityAlgorithms.HmacSha256);

    HttpResponseMessage response = await GetAsync(token);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Get_TokenWithoutExpiry_Returns401()
  {
    HttpResponseMessage response = await GetAsync(TestTokens.CreateWithoutExpiry(_factory.SigningKey, TestTokens.DevUserClaims()));

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Get_ExpiredToken_Returns401()
  {
    HttpResponseMessage response = await GetAsync(TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims(), expired: true));

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Get_TokenForAnotherAudience_Returns401()
  {
    Dictionary<string, object> claims = TestTokens.DevUserClaims();
    claims["aud"] = "account";

    HttpResponseMessage response = await GetAsync(TestTokens.Create(_factory.SigningKey, claims));

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Get_GroupOverage_Returns401()
  {
    Dictionary<string, object> claims = TestTokens.DevUserClaims();
    claims.Remove("groups");
    claims["hasgroups"] = true;

    HttpResponseMessage response = await GetAsync(TestTokens.Create(_factory.SigningKey, claims));

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  private async Task<HttpResponseMessage> GetAsync(string token)
  {
    HttpClient client = _factory.CreateClient();
    using (HttpRequestMessage request = new(HttpMethod.Get, Path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
  }
}