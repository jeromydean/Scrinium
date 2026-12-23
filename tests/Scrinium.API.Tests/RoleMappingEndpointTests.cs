using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// POC-3 slice 2: GET, POST and DELETE /api/admin/role-mappings need roles.manage (Access administrator).
public sealed class RoleMappingEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string Path = "/api/admin/role-mappings";

  private readonly ScriniumApiFactory _factory;

  public RoleMappingEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task List_AccessAdmin_ReturnsTheConfigurationMappings()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, Path, AdminToken());

    Assert.Equal(HttpStatusCode.OK, status);
    JsonElement[] items = body.EnumerateArray().ToArray();
    Assert.Contains(items, i => i.GetProperty("role").GetString() == "contributor" && i.GetProperty("principalKind").GetString() == "group" && i.GetProperty("source").GetString() == "configuration");
    Assert.Contains(items, i => i.GetProperty("role").GetString() == "import-service" && i.GetProperty("principalKind").GetString() == "service" && i.GetProperty("principalName").GetString() == ScriniumApiFactory.ServiceClientId);
    Assert.DoesNotContain(items, i => i.GetProperty("role").GetString() == "user");
  }

  [Theory]
  [InlineData("GET")]
  [InlineData("POST")]
  [InlineData("DELETE")]
  public async Task Endpoints_PersonWithoutRolesManage_Return403(string method)
  {
    string path = method == "DELETE" ? Path + "/" + Guid.NewGuid() : Path;
    string contributor = TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

    (HttpStatusCode status, _) = await SendAsync(new HttpMethod(method), path, contributor, method == "POST" ? new RoleMappingRequest("contributor", Guid.NewGuid()) : null);

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task List_NoToken_Returns401()
  {
    HttpResponseMessage response = await _factory.CreateClient().GetAsync(Path, TestContext.Current.CancellationToken);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Add_AdminMapsContributorToAGroup_Returns201GivesTheRoleAndWritesAnEvent()
  {
    string groupExternalId = Guid.NewGuid().ToString();
    Identity groupId = await CreateGroupAsync(groupExternalId);
    string member = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "member", [groupExternalId]));
    Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, Path, member)).Status);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Post, Path, AdminToken(), new RoleMappingRequest("access-admin", groupId.Value));

    Assert.Equal(HttpStatusCode.Created, status);
    Assert.Equal(("access-admin", groupId.Value, "admin"), (body.GetProperty("role").GetString(), body.GetProperty("principalId").GetGuid(), body.GetProperty("source").GetString()));
    Assert.NotEqual(JsonValueKind.Null, body.GetProperty("createdBy").ValueKind);
    Guid mappingId = body.GetProperty("id").GetGuid();
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.True(await db.OutboxMessages.AnyAsync(m => m.Type == OutboxMessageTypes.RoleMappingChanged && m.Payload.Contains(mappingId.ToString()), TestContext.Current.CancellationToken));
    }

    // The member's next sign-in carries the new role (a new token, so the principal cache doesn't answer).
    string memberAgain = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "member", [groupExternalId]));
    Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, Path, memberAgain)).Status);
  }

  [Fact]
  public async Task Add_PairAlreadyMapped_Returns409()
  {
    Identity groupId = await CreateGroupAsync(Guid.NewGuid().ToString());
    await SendAsync(HttpMethod.Post, Path, AdminToken(), new RoleMappingRequest("contributor", groupId.Value));

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Post, Path, AdminToken(), new RoleMappingRequest("contributor", groupId.Value));

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal(RoleMappingEndpoints.AlreadyMappedDetail, body.GetProperty("detail").GetString());
  }

  [Theory]
  [InlineData(null)]
  [InlineData("user")]
  [InlineData("owner")]
  public async Task Add_UnknownOrUnmappableRole_Returns400(string? role)
  {
    Identity groupId = await CreateGroupAsync(Guid.NewGuid().ToString());

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Post, Path, AdminToken(), new RoleMappingRequest(role, groupId.Value));

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal(RoleMappingEndpoints.BadRoleDetail, body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Add_PrincipalThatIsAUserOrUnknown_Returns400()
  {
    (HttpStatusCode userStatus, JsonElement userBody) = await SendAsync(HttpMethod.Post, Path, AdminToken(), new RoleMappingRequest("contributor", _factory.DevUserId.Value));
    (HttpStatusCode unknownStatus, _) = await SendAsync(HttpMethod.Post, Path, AdminToken(), new RoleMappingRequest("contributor", Guid.NewGuid()));
    (HttpStatusCode missingStatus, _) = await SendAsync(HttpMethod.Post, Path, AdminToken(), new RoleMappingRequest("contributor", null));

    Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (userStatus, unknownStatus, missingStatus));
    Assert.Equal(RoleMappingEndpoints.BadPrincipalDetail, userBody.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Delete_AdminMapping_Returns204AndRemovesIt()
  {
    Identity groupId = await CreateGroupAsync(Guid.NewGuid().ToString());
    (_, JsonElement added) = await SendAsync(HttpMethod.Post, Path, AdminToken(), new RoleMappingRequest("contributor", groupId.Value));
    Guid mappingId = added.GetProperty("id").GetGuid();

    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Delete, Path + "/" + mappingId, AdminToken());

    Assert.Equal(HttpStatusCode.NoContent, status);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.False(await db.RoleMappings.AnyAsync(m => m.Id == Identity.FromGuid(mappingId), TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task Delete_ConfigurationMapping_Returns409AndKeepsIt()
  {
    Guid mappingId;
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      mappingId = (await db.RoleMappings.FirstAsync(m => m.Source == RoleMappingSource.Configuration, TestContext.Current.CancellationToken)).Id.Value;
    }

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Delete, Path + "/" + mappingId, AdminToken());

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal(RoleMappingEndpoints.ConfigurationDetail, body.GetProperty("detail").GetString());
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.True(await db.RoleMappings.AnyAsync(m => m.Id == Identity.FromGuid(mappingId), TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task Delete_UnknownMapping_Returns404()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Delete, Path + "/" + Guid.NewGuid(), AdminToken());

    Assert.Equal(HttpStatusCode.NotFound, status);
    Assert.Equal(RoleMappingEndpoints.NotFoundDetail, body.GetProperty("detail").GetString());
  }

  // A member of the admins group, whom the test configuration makes an Access administrator.
  private string AdminToken() =>
    TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [TestTokens.AdminsGroupId]));

  private async Task<Identity> CreateGroupAsync(string externalId)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Principal group = Principal.Create(Identity.FromGuid(Guid.NewGuid()), PrincipalKind.Group, TestTokens.Issuer, externalId, "Group " + externalId[..8], null, DateTimeOffset.UtcNow);
      db.Principals.Add(group);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
      return group.Id;
    }
  }

  private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string token, object? json = null)
  {
    using (HttpRequestMessage request = new(method, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      if (json is not null)
      {
        request.Content = JsonContent.Create(json);
      }

      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      string text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
      Assert.True(response.StatusCode != HttpStatusCode.InternalServerError, text);
      using (JsonDocument body = JsonDocument.Parse(text.Length == 0 ? "{}" : text))
      {
        return (response.StatusCode, body.RootElement.Clone());
      }
    }
  }
}