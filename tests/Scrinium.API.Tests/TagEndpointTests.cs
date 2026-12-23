using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// POC-5 slice 1: GET /api/tags for anyone signed in; /api/admin/tags for a Records manager (metadata.manage).
public sealed class TagEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string AdminPath = "/api/admin/tags";

  private readonly ScriniumApiFactory _factory;

  public TagEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task List_AnySignedInUser_ReturnsActiveTagsAndArchivedOnlyOnRequest()
  {
    Guid active = await CreateAsync(UniqueName("Active"));
    Guid archived = await CreateAsync(UniqueName("Archived"));
    await SendAsync(HttpMethod.Post, AdminPath + "/" + archived + "/archive", AdminToken());

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Get, "/api/tags", UserToken());
    (_, JsonElement withArchived, _) = await SendAsync(HttpMethod.Get, "/api/tags?includeArchived=true", UserToken());

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Contains(body.EnumerateArray(), t => t.GetProperty("id").GetGuid() == active && t.GetProperty("color").GetString() == "teal");
    Assert.DoesNotContain(body.EnumerateArray(), t => t.GetProperty("id").GetGuid() == archived);
    Assert.Contains(withArchived.EnumerateArray(), t => t.GetProperty("id").GetGuid() == archived && t.GetProperty("archived").GetBoolean());
    Assert.False(body.EnumerateArray().First().TryGetProperty("documents", out _));
  }

  [Fact]
  public async Task List_TagsOfBothKinds_CarryTheirKind()
  {
    Guid tag = await CreateAsync(UniqueName("Plain"));
    Guid access = await AddAccessTagAsync();

    (_, JsonElement body, _) = await SendAsync(HttpMethod.Get, "/api/tags", UserToken());

    Assert.Equal("tag", body.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == tag).GetProperty("kind").GetString());
    Assert.Equal("access", body.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == access).GetProperty("kind").GetString());
  }

  [Fact]
  public async Task CreateByPerson_AnySignedInPerson_CreatesATag()
  {
    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Post, "/api/tags", UserToken(), new TagRequest(UniqueName("Picker"), "blue", null));

    Assert.Equal(HttpStatusCode.Created, status);
    Assert.Equal("tag", body.GetProperty("kind").GetString());
  }

  [Fact]
  public async Task AdminList_RecordsManager_DoesNotSeeAccessTags()
  {
    Guid tag = await CreateAsync(UniqueName("Kept"));
    Guid access = await AddAccessTagAsync();

    (_, JsonElement body, _) = await SendAsync(HttpMethod.Get, AdminPath + "?includeArchived=true", AdminToken());

    Assert.Contains(body.EnumerateArray(), t => t.GetProperty("id").GetGuid() == tag);
    Assert.DoesNotContain(body.EnumerateArray(), t => t.GetProperty("id").GetGuid() == access);
  }

  [Theory]
  [InlineData("GET", "")]
  [InlineData("PATCH", "")]
  [InlineData("POST", "/archive")]
  [InlineData("POST", "/restore")]
  [InlineData("DELETE", "")]
  public async Task AdminEndpoints_AccessTagId_Return404(string method, string suffix)
  {
    Guid access = await AddAccessTagAsync();

    (HttpStatusCode status, _, _) = await SendAsync(new HttpMethod(method), AdminPath + "/" + access + suffix, AdminToken(), method == "PATCH" ? new TagRequest("Renamed " + Guid.NewGuid().ToString("N")[..6], null, null) : null);

    Assert.Equal(HttpStatusCode.NotFound, status);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Tag stored = await db.Tags.AsNoTracking().SingleAsync(t => t.Id == Identity.FromGuid(access), TestContext.Current.CancellationToken);
      Assert.Equal((TagKind.Access, false), (stored.Kind, stored.IsArchived));
    }
  }

  [Fact]
  public async Task List_IfNoneMatchHoldsTheETag_Returns304UntilTheListChanges()
  {
    await CreateAsync(UniqueName("Cached"));
    (_, _, HttpResponseMessage first) = await SendAsync(HttpMethod.Get, "/api/tags", UserToken());
    string etag = first.Headers.ETag?.Tag ?? throw new InvalidOperationException("No ETag.");

    (HttpStatusCode unchanged, _, _) = await SendAsync(HttpMethod.Get, "/api/tags", UserToken(), ifNoneMatch: etag);
    await CreateAsync(UniqueName("Newer"));
    (HttpStatusCode changed, _, HttpResponseMessage after) = await SendAsync(HttpMethod.Get, "/api/tags", UserToken(), ifNoneMatch: etag);

    Assert.Equal(HttpStatusCode.NotModified, unchanged);
    Assert.Equal(HttpStatusCode.OK, changed);
    Assert.NotEqual(etag, after.Headers.ETag?.Tag);
  }

  [Fact]
  public async Task List_NoToken_Returns401()
  {
    HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/tags", TestContext.Current.CancellationToken);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Theory]
  [InlineData("GET", "")]
  [InlineData("POST", "")]
  [InlineData("PATCH", "/{id}")]
  [InlineData("POST", "/{id}/archive")]
  [InlineData("POST", "/{id}/restore")]
  [InlineData("DELETE", "/{id}")]
  public async Task AdminEndpoints_WithoutMetadataManage_Return403(string method, string suffix)
  {
    string path = AdminPath + suffix.Replace("{id}", Guid.NewGuid().ToString(), StringComparison.Ordinal);

    (HttpStatusCode status, _, _) = await SendAsync(new HttpMethod(method), path, UserToken(), method is "POST" or "PATCH" ? new TagRequest("X", "teal", null) : null);

    Assert.Equal(HttpStatusCode.Forbidden, status);
  }

  [Fact]
  public async Task Create_RecordsManager_Returns201WithTheTagAndWritesAnEventWithTheActor()
  {
    string name = UniqueName("Finance");

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new TagRequest("  " + name + " ", "Indigo", "Money"));

    Assert.Equal(HttpStatusCode.Created, status);
    Assert.Equal((name, "indigo", "Money", 0, false), (body.GetProperty("name").GetString(), body.GetProperty("color").GetString(), body.GetProperty("description").GetString(), body.GetProperty("documents").GetInt32(), body.GetProperty("archived").GetBoolean()));
    Assert.Equal("admin", body.GetProperty("createdBy").GetString());
    await AssertEventAsync(body.GetProperty("id").GetGuid(), "Created");
  }

  [Fact]
  public async Task Create_DuplicateNameIgnoringCase_Returns409()
  {
    string name = UniqueName("Dup");
    await CreateAsync(name);

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new TagRequest(name.ToUpperInvariant(), "teal", null));

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal(ListEndpointSupport.DuplicateNameDetail, body.GetProperty("detail").GetString());
  }

  [Theory]
  [InlineData(null, "teal", "The name can't be empty.")]
  [InlineData("Line\nbreak", "teal", "The name can't contain control characters such as line breaks or tabs.")]
  [InlineData("Valid", null, null)]
  [InlineData("Valid", "magenta", null)]
  public async Task Create_InvalidValues_Returns400(string? name, string? color, string? detail)
  {
    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new TagRequest(name, color, null));

    Assert.Equal(HttpStatusCode.BadRequest, status);
    Assert.Equal(detail ?? TagRules.BadColorMessage, body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Change_RenameAndRecolour_Returns200AndKeepsTheLeftOutDescription()
  {
    Guid id = await CreateAsync(UniqueName("Old"), "Keep me");
    string renamed = UniqueName("New");

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Patch, AdminPath + "/" + id, AdminToken(), new TagRequest(renamed, "red", null));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal((renamed, "red", "Keep me"), (body.GetProperty("name").GetString(), body.GetProperty("color").GetString(), body.GetProperty("description").GetString()));
    await AssertEventAsync(id, "Changed");
  }

  [Fact]
  public async Task Change_EmptyDescription_ClearsIt()
  {
    Guid id = await CreateAsync(UniqueName("Desc"), "Remove me");

    (_, JsonElement body, _) = await SendAsync(HttpMethod.Patch, AdminPath + "/" + id, AdminToken(), new TagRequest(null, null, string.Empty));

    Assert.Equal(JsonValueKind.Null, body.GetProperty("description").ValueKind);
  }

  [Fact]
  public async Task Change_UnknownTag_Returns404()
  {
    (HttpStatusCode status, _, _) = await SendAsync(HttpMethod.Patch, AdminPath + "/" + Guid.NewGuid(), AdminToken(), new TagRequest("Name", null, null));

    Assert.Equal(HttpStatusCode.NotFound, status);
  }

  [Fact]
  public async Task ArchiveAndRestore_Tag_Return200WithTheStateAndWriteEvents()
  {
    Guid id = await CreateAsync(UniqueName("Arch"));

    (HttpStatusCode archiveStatus, JsonElement archived, _) = await SendAsync(HttpMethod.Post, AdminPath + "/" + id + "/archive", AdminToken());
    (HttpStatusCode restoreStatus, JsonElement restored, _) = await SendAsync(HttpMethod.Post, AdminPath + "/" + id + "/restore", AdminToken());

    Assert.Equal((HttpStatusCode.OK, true), (archiveStatus, archived.GetProperty("archived").GetBoolean()));
    Assert.Equal((HttpStatusCode.OK, false), (restoreStatus, restored.GetProperty("archived").GetBoolean()));
    await AssertEventAsync(id, "Archived");
    await AssertEventAsync(id, "Restored");
  }

  [Fact]
  public async Task Delete_UnusedTag_Returns204AndWritesAnEvent()
  {
    Guid id = await CreateAsync(UniqueName("Del"));

    (HttpStatusCode status, _, _) = await SendAsync(HttpMethod.Delete, AdminPath + "/" + id, AdminToken());

    Assert.Equal(HttpStatusCode.NoContent, status);
    await AssertEventAsync(id, "Deleted");
    Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, AdminPath + "/" + id, AdminToken())).Status);
  }

  [Fact]
  public async Task Delete_TagOnADocument_Returns409WithTheCountAndAdminListShowsIt()
  {
    Guid id = await CreateAsync(UniqueName("Used"));
    await TagNewBundleAsync(Identity.FromGuid(id));

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Delete, AdminPath + "/" + id, AdminToken());
    (_, JsonElement list, _) = await SendAsync(HttpMethod.Get, AdminPath, AdminToken());

    Assert.Equal(HttpStatusCode.Conflict, status);
    Assert.Equal("Used by 1 document; archive it instead.", body.GetProperty("detail").GetString());
    Assert.Equal(1, list.EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == id).GetProperty("documents").GetInt32());
  }

  private static string UniqueName(string prefix) => prefix + " " + Guid.NewGuid().ToString("N")[..8];

  // A member of the admins group, whom the test configuration makes a Records manager (among others).
  private string AdminToken() =>
    TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(Guid.NewGuid().ToString(), "admin", [TestTokens.AdminsGroupId]));

  private string UserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private async Task<Guid> CreateAsync(string name, string? description = null)
  {
    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Post, AdminPath, AdminToken(), new TagRequest(name, "teal", description));
    Assert.Equal(HttpStatusCode.Created, status);
    return body.GetProperty("id").GetGuid();
  }

  // Access administrators create Access tags from slice 2; until then the test stores one.
  private async Task<Guid> AddAccessTagAsync()
  {
    Tag tag = Tag.Create(Identity.FromGuid(Guid.NewGuid()), UniqueName("Access"), TagColor.Red, null, DateTimeOffset.UtcNow, _factory.DevUserId, TagKind.Access);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Tags.Add(tag);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return tag.Id.Value;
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

  private async Task AssertEventAsync(Guid id, string action)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      List<OutboxMessage> events = await db.OutboxMessages.AsNoTracking().Where(m => m.Type == OutboxMessageTypes.TagDefinitionChanged).ToListAsync(TestContext.Current.CancellationToken);
      OutboxMessage message = Assert.Single(events, m => m.Payload.Contains(id.ToString(), StringComparison.Ordinal) && m.Payload.Contains("\"action\":\"" + action + "\"", StringComparison.Ordinal));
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