using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Scrinium.Core.Security;

namespace Scrinium.API.Tests;

// POC-4 slice 1: GET /api/me gives the client the caller's permissions.
public sealed class MeEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private readonly ScriniumApiFactory _factory;

  public MeEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task Get_Contributor_ReturnsTheirPrincipalNameAndPermissions()
  {
    JsonElement body = await GetAsync(TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()));

    Assert.Equal(_factory.DevUserId.Value, body.GetProperty("principalId").GetGuid());
    Assert.Equal("user", body.GetProperty("displayName").GetString());
    Assert.Equal([Permissions.DocumentsUpload], body.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
  }

  [Fact]
  public async Task Get_SystemAdmin_IncludesSystemHealthAndMaintain()
  {
    JsonElement body = await GetAsync(TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [TestTokens.AdminsGroupId])));

    string[] permissions = body.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToArray();
    Assert.Contains(Permissions.SystemHealth, permissions);
    Assert.Contains(Permissions.SystemMaintain, permissions);
    Assert.Equal(permissions.Order(StringComparer.Ordinal), permissions);
  }

  [Fact]
  public async Task Get_NoToken_Returns401()
  {
    HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/me", TestContext.Current.CancellationToken);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  private async Task<JsonElement> GetAsync(string token)
  {
    using (HttpRequestMessage request = new(HttpMethod.Get, "/api/me"))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      Assert.Equal(HttpStatusCode.OK, response.StatusCode);
      return JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement.Clone();
    }
  }
}