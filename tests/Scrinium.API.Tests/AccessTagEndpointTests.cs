using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// POC-5b slice 2: GET /api/access-tags for anyone signed in; /api/admin/access-tags for an Access administrator
// (access-tags.manage). Each test makes its own tags (unique names) in the class's shared database.
public sealed class AccessTagEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string AdminPath = "/api/admin/access-tags";

  private readonly ScriniumApiFactory _factory;

  public AccessTagEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Theory]
  [InlineData("GET", "")]
  [InlineData("GET", "/routing-map")]
  [InlineData("POST", "")]
  [InlineData("GET", "/00000000-0000-0000-0000-000000000001/impact")]
  [InlineData("PUT", "/00000000-0000-0000-0000-000000000001/grants")]
  [InlineData("PUT", "/00000000-0000-0000-0000-000000000001/delegates")]
  [InlineData("DELETE", "/00000000-0000-0000-0000-000000000001")]
  public async Task AdminEndpoints_WithoutAccessTagsManage_Return403(string method, string suffix)
  {
    object? body = method is "POST" or "PUT" ? new { } : null;

    (HttpStatusCode status, _, _) = await SendAsync(new HttpMethod(method), AdminPath + suffix, StaffUserToken(), body);

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task Create_AccessAdministrator_Returns201WithGrantsAndDelegationAndWritesBothEventsWithTheActor()
  {
    string name = UniqueName("Coding");

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new AccessTagCreateRequest(
      name,
      "teal",
      "Coding works these",
      [new AccessTagGrantRequest(_factory.StaffGroupId.Value, "write", KeepReadAfterHandOff: true)],
      [_factory.ContributorsGroupId.Value],
      [_factory.StaffGroupId.Value]));

    Assert.Equal(HttpStatusCode.Created, status);
    Guid id = body.GetProperty("id").GetGuid();
    JsonElement grant = Assert.Single(body.GetProperty("grants").EnumerateArray());
    Assert.Equal((_factory.StaffGroupId.Value, "staff", "write", true), (grant.GetProperty("groupId").GetGuid(), grant.GetProperty("groupName").GetString(), grant.GetProperty("level").GetString(), grant.GetProperty("keepReadAfterHandOff").GetBoolean()));
    Assert.Equal(["contributors"], body.GetProperty("addedBy").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
    Assert.Equal(["staff"], body.GetProperty("removedBy").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
    Assert.Equal((0, 0), (body.GetProperty("documents").GetInt32(), body.GetProperty("pendingDocuments").GetInt32()));
    await AssertEventAsync(OutboxMessageTypes.TagDefinitionChanged, id);
    await AssertEventAsync(OutboxMessageTypes.AccessTagRuleChanged, id);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.Equal(TagKind.Access, (await db.Tags.AsNoTracking().SingleAsync(t => t.Id == Identity.FromGuid(id), TestContext.Current.CancellationToken)).Kind);
    }
  }

  [Fact]
  public async Task Create_NameATagAlreadyHas_Returns409()
  {
    string name = UniqueName("Shared");
    (HttpStatusCode created, _, _) = await SendAsync(HttpMethod.Post, "/api/tags", UserToken(), new TagRequest(name, "blue", null));
    Assert.Equal(HttpStatusCode.Created, created);

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), Request(name.ToUpperInvariant()));

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal(ListEndpointSupport.DuplicateNameDetail, body.GetProperty("detail").GetString());
  }

  [Theory]
  [InlineData("none")]
  [InlineData("manage")]
  [InlineData("delete")]
  [InlineData("user")]
  [InlineData("duplicate")]
  [InlineData("six")]
  public async Task Create_InvalidGrants_Returns400(string kind)
  {
    Guid staff = _factory.StaffGroupId.Value;
    IReadOnlyList<AccessTagGrantRequest> grants = kind switch
    {
      "none" => [],
      "manage" => [new AccessTagGrantRequest(staff, "manage")],
      "delete" => [new AccessTagGrantRequest(staff, "delete")],
      "user" => [new AccessTagGrantRequest(_factory.DevUserId.Value, "read")],
      "duplicate" => [new AccessTagGrantRequest(staff, "read"), new AccessTagGrantRequest(staff, "write")],
      _ => Enumerable.Range(0, 6).Select(_ => new AccessTagGrantRequest(staff, "read")).ToList(),
    };

    (HttpStatusCode status, _, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new AccessTagCreateRequest(UniqueName("Bad"), "teal", null, grants));

    Assert.Equal(HttpStatusCode.BadRequest, status);
  }

  [Fact]
  public async Task Change_Rename_Returns200AndWritesTagDefinitionChanged()
  {
    Guid id = await CreateAsync();
    string name = UniqueName("Renamed");

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Patch, AdminPath + "/" + id, AdminToken(), new TagRequest(name, "red", null));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal((name, "red"), (body.GetProperty("name").GetString(), body.GetProperty("color").GetString()));
    Assert.Equal(2, await CountEventsAsync(OutboxMessageTypes.TagDefinitionChanged, id));
  }

  [Fact]
  public async Task ReplaceGrants_NewLevelAndGroup_Returns200AndWritesARuleChangeWithTheActor()
  {
    Guid id = await CreateAsync();

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Put, AdminPath + "/" + id + "/grants", AdminToken(), new AccessTagGrantsRequest(
      [new AccessTagGrantRequest(_factory.StaffGroupId.Value, "read"), new AccessTagGrantRequest(_factory.ContributorsGroupId.Value, "write", true)]));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(
      [("contributors", "write", true), ("staff", "read", false)],
      body.GetProperty("grants").EnumerateArray().Select(g => (g.GetProperty("groupName").GetString(), g.GetProperty("level").GetString(), g.GetProperty("keepReadAfterHandOff").GetBoolean())));
    Assert.Equal(2, await CountEventsAsync(OutboxMessageTypes.AccessTagRuleChanged, id));
  }

  [Fact]
  public async Task ReplaceGrants_SameGrants_ChangesNothingAndWritesNoEvent()
  {
    Guid id = await CreateAsync();

    (HttpStatusCode status, _, _) = await SendAsync(HttpMethod.Put, AdminPath + "/" + id + "/grants", AdminToken(), new AccessTagGrantsRequest([new AccessTagGrantRequest(_factory.StaffGroupId.Value, "write")]));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(1, await CountEventsAsync(OutboxMessageTypes.AccessTagRuleChanged, id));
  }

  [Fact]
  public async Task ReplaceDelegates_NewGroups_Returns200AndWritesARuleChange()
  {
    Guid id = await CreateAsync();

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Put, AdminPath + "/" + id + "/delegates", AdminToken(), new AccessTagDelegatesRequest([_factory.StaffGroupId.Value], []));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(["staff"], body.GetProperty("addedBy").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
    Assert.Empty(body.GetProperty("removedBy").EnumerateArray());
    Assert.Equal(2, await CountEventsAsync(OutboxMessageTypes.AccessTagRuleChanged, id));
  }

  [Fact]
  public async Task UnknownOrPlainTagId_Returns404()
  {
    (_, JsonElement plain, _) = await SendAsync(HttpMethod.Post, "/api/tags", UserToken(), new TagRequest(UniqueName("Plain"), "blue", null));

    (HttpStatusCode unknown, _, _) = await SendAsync(HttpMethod.Get, AdminPath + "/" + Guid.NewGuid(), AdminToken());
    (HttpStatusCode tag, _, _) = await SendAsync(HttpMethod.Put, AdminPath + "/" + plain.GetProperty("id").GetGuid() + "/grants", AdminToken(), new AccessTagGrantsRequest([new AccessTagGrantRequest(_factory.StaffGroupId.Value, "read")]));

    Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (unknown, tag));
  }

  [Fact]
  public async Task ArchiveAndRestore_AccessTag_Return200WithTheStateAndWriteEvents()
  {
    Guid id = await CreateAsync();

    (_, JsonElement archived, _) = await SendAsync(HttpMethod.Post, AdminPath + "/" + id + "/archive", AdminToken());
    (_, JsonElement restored, _) = await SendAsync(HttpMethod.Post, AdminPath + "/" + id + "/restore", AdminToken());

    Assert.Equal((true, false), (archived.GetProperty("archived").GetBoolean(), restored.GetProperty("archived").GetBoolean()));
    Assert.Equal(3, await CountEventsAsync(OutboxMessageTypes.TagDefinitionChanged, id));
  }

  [Fact]
  public async Task Delete_Unused_Returns204AndRemovesTheGrants()
  {
    Guid id = await CreateAsync();

    (HttpStatusCode status, _, _) = await SendAsync(HttpMethod.Delete, AdminPath + "/" + id, AdminToken());

    Assert.Equal(HttpStatusCode.NoContent, status);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.False(await db.AccessTagGrants.AnyAsync(g => g.TagId == Identity.FromGuid(id), TestContext.Current.CancellationToken));
      Assert.False(await db.AccessTagDelegations.AnyAsync(d => d.TagId == Identity.FromGuid(id), TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task DeleteAndImpact_TagOnADocument_Return409AndTheCount()
  {
    Guid id = await CreateAsync();
    await TagNewBundleAsync(Identity.FromGuid(id));

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Delete, AdminPath + "/" + id, AdminToken());
    (_, JsonElement impact, _) = await SendAsync(HttpMethod.Get, AdminPath + "/" + id + "/impact", AdminToken());

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal("Used by 1 document; archive it instead.", body.GetProperty("detail").GetString());
    Assert.Equal(1, impact.GetProperty("documents").GetInt32());
  }

  [Fact]
  public async Task RoutingMap_ActiveTag_HasACellPerNamedGroup()
  {
    Guid id = await CreateAsync(addedBy: [_factory.ContributorsGroupId.Value], removedBy: [_factory.StaffGroupId.Value]);

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Get, AdminPath + "/routing-map", AdminToken());

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Contains(body.GetProperty("tags").EnumerateArray(), t => t.GetProperty("id").GetGuid() == id && t.GetProperty("kind").GetString() == "access");
    Assert.Contains(body.GetProperty("groups").EnumerateArray(), g => g.GetProperty("id").GetGuid() == _factory.ContributorsGroupId.Value);
    JsonElement[] cells = body.GetProperty("cells").EnumerateArray().Where(c => c.GetProperty("tagId").GetGuid() == id).ToArray();
    JsonElement staff = cells.Single(c => c.GetProperty("groupId").GetGuid() == _factory.StaffGroupId.Value);
    JsonElement contributors = cells.Single(c => c.GetProperty("groupId").GetGuid() == _factory.ContributorsGroupId.Value);
    Assert.Equal((false, true, "write", false), (staff.GetProperty("adds").GetBoolean(), staff.GetProperty("removes").GetBoolean(), staff.GetProperty("gets").GetString(), staff.GetProperty("keepsRead").GetBoolean()));
    Assert.Equal((true, false, JsonValueKind.Null), (contributors.GetProperty("adds").GetBoolean(), contributors.GetProperty("removes").GetBoolean(), contributors.GetProperty("gets").ValueKind));
  }

  [Fact]
  public async Task ListActive_OrdinaryUser_SaysWhatTheirGroupsMayDoAndAnswers304OnTheETag()
  {
    Guid id = await CreateAsync(addedBy: [_factory.ContributorsGroupId.Value], removedBy: [_factory.StaffGroupId.Value]);

    (HttpStatusCode status, JsonElement body, HttpResponseMessage response) = await SendAsync(HttpMethod.Get, "/api/access-tags", StaffUserToken());
    (HttpStatusCode again, _, _) = await SendAsync(HttpMethod.Get, "/api/access-tags", StaffUserToken(), ifNoneMatch: response.Headers.ETag?.Tag);

    Assert.Equal((HttpStatusCode.OK, HttpStatusCode.NotModified), (status, again));
    JsonElement tag = body.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == id);
    Assert.Equal((false, true), (tag.GetProperty("mayAdd").GetBoolean(), tag.GetProperty("mayRemove").GetBoolean()));
    Assert.Equal("staff", Assert.Single(tag.GetProperty("grants").EnumerateArray()).GetProperty("groupName").GetString());
  }

  [Fact]
  public async Task ListActive_ArchivedTag_IsLeftOut()
  {
    Guid id = await CreateAsync();
    await SendAsync(HttpMethod.Post, AdminPath + "/" + id + "/archive", AdminToken());

    (_, JsonElement body, _) = await SendAsync(HttpMethod.Get, "/api/access-tags", StaffUserToken());

    Assert.DoesNotContain(body.EnumerateArray(), t => t.GetProperty("id").GetGuid() == id);
  }

  private static string UniqueName(string prefix) => prefix + " " + Guid.NewGuid().ToString("N")[..8];

  // A member of the admins group, whom the test configuration makes an Access administrator (among others).
  private string AdminToken() =>
    TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [TestTokens.AdminsGroupId]));

  private string StaffUserToken() =>
    TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "staffer", [TestTokens.StaffGroupId]));

  private string UserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private AccessTagCreateRequest Request(string name, IReadOnlyList<Guid>? addedBy = null, IReadOnlyList<Guid>? removedBy = null) =>
    new(name, "teal", null, [new AccessTagGrantRequest(_factory.StaffGroupId.Value, "write")], addedBy, removedBy);

  [Fact]
  public async Task AdminGet_TaggedBundleWithoutItsGrantRow_CountsItAsPending()
  {
    // A bundle tagged directly, without the grant rows tagging writes: what the re-apply has still to bring in line.
    Guid id = await CreateAsync();
    await TagNewBundleAsync(Identity.FromGuid(id));

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Get, AdminPath + "/" + id, AdminToken());

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal((1, 1), (body.GetProperty("documents").GetInt32(), body.GetProperty("pendingDocuments").GetInt32()));
  }

  private async Task<Guid> CreateAsync(IReadOnlyList<Guid>? addedBy = null, IReadOnlyList<Guid>? removedBy = null)
  {
    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), Request(UniqueName("Access"), addedBy, removedBy));
    Assert.Equal(HttpStatusCode.Created, status);
    return body.GetProperty("id").GetGuid();
  }

  private async Task TagNewBundleAsync(Identity tagId)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken), DateTimeOffset.UtcNow, _factory.DevUserId);
      db.Bundles.Add(bundle);
      db.BundleTags.Add(BundleTag.Create(bundle.Id, tagId, DateTimeOffset.UtcNow, _factory.DevUserId));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
  }

  private async Task<int> CountEventsAsync(string type, Guid id)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      List<OutboxMessage> events = await db.OutboxMessages.AsNoTracking().Where(m => m.Type == type).ToListAsync(TestContext.Current.CancellationToken);
      return events.Count(m => m.Payload.Contains(id.ToString(), StringComparison.Ordinal));
    }
  }

  private async Task AssertEventAsync(string type, Guid id)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      List<OutboxMessage> events = await db.OutboxMessages.AsNoTracking().Where(m => m.Type == type).ToListAsync(TestContext.Current.CancellationToken);
      OutboxMessage message = Assert.Single(events, m => m.Payload.Contains(id.ToString(), StringComparison.Ordinal));
      Assert.Equal(ActorKind.User, message.ActorKind);
    }
  }

  private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> SendAsync(HttpMethod method, string path, string token, object? json = null, string? ifNoneMatch = null)
  {
    using (HttpRequestMessage request = new(method, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      if (ifNoneMatch is not null)
      {
        request.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(ifNoneMatch));
      }

      if (json is not null)
      {
        request.Content = JsonContent.Create(json);
      }

      HttpResponseMessage response = await _factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
      string text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
      Assert.True(response.StatusCode != HttpStatusCode.InternalServerError, text);
      using (JsonDocument body = JsonDocument.Parse(text.Length == 0 ? "{}" : text))
      {
        return (response.StatusCode, body.RootElement.Clone(), response);
      }
    }
  }
}