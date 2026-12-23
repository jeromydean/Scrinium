using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// SEC-1: GET and PUT /api/bundles/{id}/access, the principal picker and the inspector's CanManageAccess.
// Each test uploads as an owner of its own (a fresh subject in the contributors group); the default group
// (staff) gets Read on every upload.
public sealed class AccessEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private readonly ScriniumApiFactory _factory;

  public AccessEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task Get_OwnersUpload_ShowsTheUploadDefaults()
  {
    (string owner, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, AccessPath(bundleId), owner);

    Assert.Equal(HttpStatusCode.OK, status);
    JsonElement[] entries = body.GetProperty("entries").EnumerateArray().ToArray();
    Assert.Equal(2, entries.Length);
    Assert.Contains(entries, e => e.GetProperty("principalId").GetGuid() == ownerId && e.GetProperty("kind").GetString() == "user" && e.GetProperty("level").GetString() == "manage" && e.GetProperty("source").GetString() == "upload_default");
    Assert.Contains(entries, e => e.GetProperty("principalId").GetGuid() == _factory.StaffGroupId.Value && e.GetProperty("kind").GetString() == "group" && e.GetProperty("level").GetString() == "read" && e.GetProperty("displayName").GetString() == "staff");
  }

  [Fact]
  public async Task Get_ReaderThroughTheDefaultGroup_Returns403()
  {
    (_, _, Guid bundleId) = await UploadAsOwnerAsync();
    string reader = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "reader", [TestTokens.StaffGroupId]));

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, AccessPath(bundleId), reader);

    Assert.Equal(HttpStatusCode.Forbidden, status);
    Assert.Equal(AccessEndpoints.NotManagerDetail, body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Get_SomeoneWithoutAnEntry_Returns404()
  {
    (_, _, Guid bundleId) = await UploadAsOwnerAsync();

    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Get, AccessPath(bundleId), Stranger());

    Assert.Equal(HttpStatusCode.NotFound, status);
  }

  [Fact]
  public async Task Get_AccessAdministratorWithoutAnEntry_Returns200()
  {
    (_, _, Guid bundleId) = await UploadAsOwnerAsync();

    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Get, AccessPath(bundleId), AccessAdmin());

    Assert.Equal(HttpStatusCode.OK, status);
  }

  [Fact]
  public async Task Get_Service_Returns403()
  {
    (_, _, Guid bundleId) = await UploadAsOwnerAsync();

    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Get, AccessPath(bundleId), TestTokens.Create(_factory.SigningKey, TestTokens.ServiceClaims(ScriniumApiFactory.ServiceClientId)));

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task Put_OwnerAddsSomeoneWithRead_SavesItSendsBundleIndexedAndTheyCanReadTheBundle()
  {
    (string owner, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();
    string colleagueSubject = Guid.NewGuid().ToString();
    string colleague = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(colleagueSubject, "colleague", []));
    Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, "/api/bundles/" + bundleId, colleague)).Status);
    Guid colleagueId = await PrincipalIdAsync(colleagueSubject);
    int indexedBefore = await CountMessagesAsync(OutboxMessageTypes.BundleIndexed);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Put, AccessPath(bundleId), owner, new AccessUpdateRequest([new AccessEntryRequest(ownerId, "manage"), new AccessEntryRequest(colleagueId, "read")], null));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(3, body.GetProperty("entries").GetArrayLength());
    Assert.Equal(indexedBefore + 1, await CountMessagesAsync(OutboxMessageTypes.BundleIndexed));
    Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/bundles/" + bundleId, colleague)).Status);
  }

  [Fact]
  public async Task Put_OwnerRemovesTheDefaultGroup_ReadersLoseTheBundle()
  {
    (string owner, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();
    string reader = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "reader", [TestTokens.StaffGroupId]));
    Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/bundles/" + bundleId, reader)).Status);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Put, AccessPath(bundleId), owner, new AccessUpdateRequest([new AccessEntryRequest(ownerId, "manage")], [_factory.StaffGroupId.Value]));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(1, body.GetProperty("entries").GetArrayLength());
    Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, "/api/bundles/" + bundleId, reader)).Status);
  }

  [Fact]
  public async Task Put_LeavingOutTheDefaultGroupWithoutRemovingIt_KeepsIt()
  {
    (string owner, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();

    (_, JsonElement body) = await SendAsync(HttpMethod.Put, AccessPath(bundleId), owner, new AccessUpdateRequest([new AccessEntryRequest(ownerId, "manage")], null));

    Assert.Contains(body.GetProperty("entries").EnumerateArray(), e => e.GetProperty("principalId").GetGuid() == _factory.StaffGroupId.Value);
  }

  [Fact]
  public async Task Put_RemovingTheLastManage_Returns409()
  {
    (string owner, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Put, AccessPath(bundleId), owner, new AccessUpdateRequest([], [ownerId]));

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal(AccessEndpoints.LastManageDetail, body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Put_UnknownPrincipal_Returns400()
  {
    (string owner, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Put, AccessPath(bundleId), owner, new AccessUpdateRequest([new AccessEntryRequest(ownerId, "manage"), new AccessEntryRequest(Guid.NewGuid(), "read")], null));

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal(AccessEndpoints.UnknownPrincipalDetail, body.GetProperty("detail").GetString());
  }

  [Theory]
  [InlineData("owner")]
  [InlineData(null)]
  public async Task Put_BadLevel_Returns400(string? level)
  {
    (string owner, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Put, AccessPath(bundleId), owner, new AccessUpdateRequest([new AccessEntryRequest(ownerId, level)], null));

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal(AccessEndpoints.BadEntryDetail, body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Put_SamePrincipalTwice_Returns400()
  {
    (string owner, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Put, AccessPath(bundleId), owner, new AccessUpdateRequest([new AccessEntryRequest(ownerId, "manage"), new AccessEntryRequest(ownerId, "read")], null));

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal(AccessEndpoints.DuplicateDetail, body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Put_ReaderThroughTheDefaultGroup_Returns403()
  {
    (_, Guid ownerId, Guid bundleId) = await UploadAsOwnerAsync();
    string reader = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "reader", [TestTokens.StaffGroupId]));

    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Put, AccessPath(bundleId), reader, new AccessUpdateRequest([new AccessEntryRequest(ownerId, "manage")], null));

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task Details_OwnerAndReader_SayWhoMayManageAccess()
  {
    (string owner, _, Guid bundleId) = await UploadAsOwnerAsync();
    string reader = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "reader", [TestTokens.StaffGroupId]));

    (_, JsonElement ownerView) = await SendAsync(HttpMethod.Get, "/api/bundles/" + bundleId, owner);
    (_, JsonElement readerView) = await SendAsync(HttpMethod.Get, "/api/bundles/" + bundleId, reader);

    Assert.True(ownerView.GetProperty("canManageAccess").GetBoolean());
    Assert.False(readerView.GetProperty("canManageAccess").GetBoolean());
  }

  [Fact]
  public async Task Principals_SomeoneWithManageSomewhere_FindsPeopleAndGroups()
  {
    (string owner, _, _) = await UploadAsOwnerAsync();

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, "/api/principals?query=staf&kinds=group&limit=5", owner);

    Assert.Equal(HttpStatusCode.OK, status);
    JsonElement staff = Assert.Single(body.EnumerateArray(), p => p.GetProperty("id").GetGuid() == _factory.StaffGroupId.Value);
    Assert.Equal(("group", "staff"), (staff.GetProperty("kind").GetString(), staff.GetProperty("displayName").GetString()));
  }

  [Fact]
  public async Task Principals_SomeoneWithoutManageAnywhere_Returns403()
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, "/api/principals?query=a", Stranger());

    Assert.Equal(HttpStatusCode.Forbidden, status);
    Assert.Equal(AccessEndpoints.NoPickerDetail, body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Principals_AccessAdministrator_Returns200()
  {
    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Get, "/api/principals", AccessAdmin());

    Assert.Equal(HttpStatusCode.OK, status);
  }

  [Theory]
  [InlineData("/api/principals?kinds=role")]
  [InlineData("/api/principals?limit=0")]
  [InlineData("/api/principals?limit=51")]
  public async Task Principals_BadParameters_Return400(string path)
  {
    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Get, path, AccessAdmin());

    Assert.Equal(HttpStatusCode.BadRequest, status);
  }

  [Fact]
  public async Task RegisterGroup_WithoutProviderAndOneConfigured_CreatesTheGroup()
  {
    string groupId = Guid.NewGuid().ToString();

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Post, "/api/principals/groups", AccessAdmin(), new GroupRegistrationRequest(null, groupId, "Night shift"));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(("group", "Night shift"), (body.GetProperty("kind").GetString(), body.GetProperty("displayName").GetString()));
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Principal group = await db.Principals.SingleAsync(p => p.Id == Identity.FromGuid(body.GetProperty("id").GetGuid()), TestContext.Current.CancellationToken);
      Assert.Equal((PrincipalKind.Group, TestTokens.Issuer, groupId), (group.Kind, group.Issuer, group.ExternalId));
    }
  }

  [Theory]
  [InlineData("other", "group-1")]
  [InlineData(null, " ")]
  public async Task RegisterGroup_UnknownProviderOrNoGroupId_Returns400(string? provider, string groupId)
  {
    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Post, "/api/principals/groups", AccessAdmin(), new GroupRegistrationRequest(provider, groupId, null));

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal(AccessEndpoints.BadGroupDetail, body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task RegisterGroup_SomeoneWithoutManageAnywhere_Returns403()
  {
    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Post, "/api/principals/groups", Stranger(), new GroupRegistrationRequest(null, "group-1", null));

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  private static string AccessPath(Guid bundleId) => "/api/bundles/" + bundleId + "/access";

  private string Stranger() => TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "stranger", []));

  private string AccessAdmin() => TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [TestTokens.AdminsGroupId]));

  // A fresh contributor uploads a file: they get Manage, the default group (staff) Read.
  private async Task<(string Token, Guid PrincipalId, Guid BundleId)> UploadAsOwnerAsync()
  {
    string subject = Guid.NewGuid().ToString();
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(subject, "owner", [TestTokens.ContributorsGroupId]));
    using (MultipartFormDataContent form = new())
    {
      ByteArrayContent file = new(Encoding.ASCII.GetBytes("%PDF-1.4 synthetic access test " + Guid.NewGuid()));
      file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
      form.Add(file, "file", "access.pdf");
      using (HttpRequestMessage request = new(HttpMethod.Post, "/api/documents/upload") { Content = form })
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
          return (token, await PrincipalIdAsync(subject), body.RootElement.GetProperty("bundleId").GetGuid());
        }
      }
    }
  }

  private async Task<Guid> PrincipalIdAsync(string subject)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      return (await db.Principals.SingleAsync(p => p.Kind == PrincipalKind.User && p.ExternalId == subject, TestContext.Current.CancellationToken)).Id.Value;
    }
  }

  private async Task<int> CountMessagesAsync(string type)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      return await db.OutboxMessages.CountAsync(m => m.Type == type, TestContext.Current.CancellationToken);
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