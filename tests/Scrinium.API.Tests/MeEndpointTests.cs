using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.API.Tests;

// POC-4 slice 1: GET /api/me gives the client the caller's permissions. UI-33: and their groups, roles and why.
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
  public async Task Get_Contributor_ReturnsEmailProviderGroupsAndRolesWithTheirGroup()
  {
    JsonElement body = await GetAsync(TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()));

    Assert.Equal("user@example.test", body.GetProperty("email").GetString());
    Assert.Equal(TestTokens.ProviderName, body.GetProperty("provider").GetString());
    Assert.Equal(
      [("contributors", _factory.ContributorsGroupId.Value), ("staff", _factory.StaffGroupId.Value)],
      body.GetProperty("groups").EnumerateArray().Select(g => (g.GetProperty("name").GetString(), g.GetProperty("id").GetGuid())));
    Assert.Equal(["user:User:", "contributor:Contributor:contributors"], RolesOf(body));
  }

  [Fact]
  public async Task Get_MappingRemovedAfterTheTokenWasResolved_KeepsTheRoleWithoutAGroup()
  {
    string groupId = Guid.NewGuid().ToString();
    RoleMapping mapping = await MapAsync(groupId, "reviewers", "records-manager");
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "reviewer", [groupId]));
    Assert.Contains("records-manager:Records manager:reviewers", RolesOf(await GetAsync(token)));

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.RoleMappings.Remove(mapping);
      await db.SaveChangesAsync(Ct);
    }

    JsonElement body = await GetAsync(token);

    Assert.Contains("records-manager:Records manager:", RolesOf(body));
    Assert.Contains(Permissions.MetadataManage, body.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
  }

  [Fact]
  public async Task Get_NoGroups_ReturnsOnlyTheUserRole()
  {
    JsonElement body = await GetAsync(TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "loner", [])));

    Assert.Empty(body.GetProperty("groups").EnumerateArray());
    Assert.Equal(["user:User:"], RolesOf(body));
    Assert.Empty(body.GetProperty("permissions").EnumerateArray());
  }

  [Fact]
  public async Task Get_Service_ReturnsNoGroupsAndNoRoles()
  {
    JsonElement body = await GetAsync(TestTokens.Create(_factory.SigningKey, TestTokens.ServiceClaims(ScriniumApiFactory.ServiceClientId)));

    Assert.Equal(ScriniumApiFactory.ServiceClientId, body.GetProperty("displayName").GetString());
    Assert.Equal(JsonValueKind.Null, body.GetProperty("email").ValueKind);
    Assert.Empty(body.GetProperty("groups").EnumerateArray());
    Assert.Empty(body.GetProperty("roles").EnumerateArray());
    Assert.Equal([Permissions.UploadsService], body.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
  }

  [Fact]
  public async Task Get_SameTokenTwiceThenANewOne_KeepsThenMovesAccessCheckedAt()
  {
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

    DateTimeOffset first = (await GetAsync(token)).GetProperty("accessCheckedAt").GetDateTimeOffset();
    DateTimeOffset second = (await GetAsync(token)).GetProperty("accessCheckedAt").GetDateTimeOffset();
    DateTimeOffset renewed = (await GetAsync(TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()))).GetProperty("accessCheckedAt").GetDateTimeOffset();

    Assert.Equal(first, second);
    Assert.True(renewed > first);
  }

  [Fact]
  public async Task Get_NoToken_Returns401()
  {
    HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/me", TestContext.Current.CancellationToken);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  private static CancellationToken Ct => TestContext.Current.CancellationToken;

  // Each role as "key:name:through".
  private static string[] RolesOf(JsonElement body) =>
    body.GetProperty("roles").EnumerateArray()
      .Select(r => string.Join(':', r.GetProperty("key").GetString(), r.GetProperty("name").GetString(), string.Join(',', r.GetProperty("through").EnumerateArray().Select(t => t.GetString()))))
      .ToArray();

  private async Task<RoleMapping> MapAsync(string groupId, string groupName, string roleKey)
  {
    // The role principals exist once the host has started.
    _factory.CreateClient();
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      PrincipalRepository principals = new(db, new UuidV7IdGenerator(TimeProvider.System), TimeProvider.System);
      Principal group = await principals.ResolveGroupAsync(TestTokens.Issuer, groupId, groupName, Ct);
      Assert.True(PrincipalTokens.TryParse(_factory.RoleToken(roleKey), out _, out Identity roleId));
      RoleMapping mapping = RoleMapping.Create(Identity.FromGuid(Guid.NewGuid()), roleId, group.Id, RoleMappingSource.Admin, TimeProvider.System.GetUtcNow(), _factory.DevUserId);
      db.RoleMappings.Add(mapping);
      await db.SaveChangesAsync(Ct);
      return mapping;
    }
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