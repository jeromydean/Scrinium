using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scrinium.API.Endpoints;
using Scrinium.Core.Constants;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Services;

namespace Scrinium.API.Tests;

// POC-5 slice 2: the properties in GET /api/bundles/{id}, PATCH .../properties, PUT/DELETE .../tags/{tagId} and GET .../tags/addable.
public sealed class BundlePropertiesEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly ScriniumApiFactory _factory;

  public BundlePropertiesEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task GetDetails_NewBundle_HasVersionOneAsETagNoPropertiesAndCanEdit()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);

    (HttpStatusCode status, JsonElement body, HttpResponseMessage response) = await SendAsync(HttpMethod.Get, DetailsPath(bundle), UserToken());

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal("\"1\"", response.Headers.ETag?.Tag);
    Assert.Equal(1, body.GetProperty("propertiesVersion").GetInt64());
    Assert.Equal(JsonValueKind.Null, body.GetProperty("title").ValueKind);
    Assert.Equal(JsonValueKind.Null, body.GetProperty("documentType").ValueKind);
    Assert.Empty(body.GetProperty("tags").EnumerateArray());
    Assert.Equal(JsonValueKind.Null, body.GetProperty("propertiesChangedBy").ValueKind);
    Assert.True(body.GetProperty("canEdit").GetBoolean());
  }

  [Fact]
  public async Task GetDetails_ReadOnlyBundle_CannotEditAndCannotRemoveTags()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Read);
    Identity tag = await AddTagAsync("Reviewed", archived: false);
    await TagDirectlyAsync(bundle, tag);

    (_, JsonElement body, _) = await SendAsync(HttpMethod.Get, DetailsPath(bundle), UserToken());

    Assert.False(body.GetProperty("canEdit").GetBoolean());
    JsonElement only = Assert.Single(body.GetProperty("tags").EnumerateArray());
    Assert.Equal((tag.Value, "teal", false, "tag"), (only.GetProperty("id").GetGuid(), only.GetProperty("color").GetString(), only.GetProperty("canRemove").GetBoolean(), only.GetProperty("kind").GetString()));
  }

  [Fact]
  public async Task Patch_CurrentVersion_Returns200WithTheNewValuesYouAndTheNextETag()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    Identity type = await AddTypeAsync("Contract", archived: false);

    (HttpStatusCode status, JsonElement body, HttpResponseMessage response) = await PatchAsync(bundle, "\"1\"", new { title = " Signed lease ", documentTypeId = type.Value });

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal("\"2\"", response.Headers.ETag?.Tag);
    Assert.Equal((2L, "Signed lease", BundlePropertiesEndpoints.YouName), (body.GetProperty("propertiesVersion").GetInt64(), body.GetProperty("title").GetString(), body.GetProperty("propertiesChangedBy").GetString()));
    Assert.Equal(type.Value, body.GetProperty("documentType").GetProperty("id").GetGuid());
    (_, JsonElement details, _) = await SendAsync(HttpMethod.Get, DetailsPath(bundle), UserToken());
    Assert.Equal(("Signed lease", "Signed lease"), (details.GetProperty("title").GetString(), details.GetProperty("displayTitle").GetString()));
  }

  [Fact]
  public async Task Patch_StaleVersion_Returns412WithTheCurrentValuesAndETag()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    await PatchAsync(bundle, "\"1\"", new { title = "Theirs" });

    (HttpStatusCode status, JsonElement body, HttpResponseMessage response) = await PatchAsync(bundle, "\"1\"", new { title = "Mine" });

    Assert.Equal(HttpStatusCode.PreconditionFailed, status);
    Assert.Equal("\"2\"", response.Headers.ETag?.Tag);
    Assert.Equal("Theirs", body.GetProperty("title").GetString());
  }

  [Fact]
  public async Task Patch_WithoutIfMatch_Returns428()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);

    (HttpStatusCode status, JsonElement body, _) = await PatchAsync(bundle, ifMatch: null, new { title = "x" });

    Assert.Equal((HttpStatusCode.PreconditionRequired, BundlePropertiesEndpoints.IfMatchRequiredDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Theory]
  [InlineData("\"abc\"")]
  [InlineData("*")]
  [InlineData("\"1\", \"2\"")]
  public async Task Patch_BadIfMatch_Returns400(string ifMatch)
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);

    (HttpStatusCode status, JsonElement body, _) = await PatchAsync(bundle, ifMatch, new { title = "x" });

    Assert.Equal((HttpStatusCode.BadRequest, BundlePropertiesEndpoints.BadIfMatchDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Theory]
  [InlineData("{}")]
  [InlineData("[]")]
  [InlineData("{\"title\":5}")]
  [InlineData("{\"documentTypeId\":\"not-an-id\"}")]
  [InlineData("not json")]
  public async Task Patch_BadBody_Returns400(string json)
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);

    (HttpStatusCode status, JsonElement body, _) = await PatchRawAsync(bundle, "\"1\"", json);

    Assert.Equal((HttpStatusCode.BadRequest, BundlePropertiesEndpoints.BadBodyDetail), (status, body.GetProperty("detail").GetString()));
  }

  [Fact]
  public async Task Patch_FieldLeftOutStaysAndFieldSentAsNullIsCleared()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    Identity type = await AddTypeAsync("Invoice", archived: false);
    await PatchAsync(bundle, "\"1\"", new { title = "Kept", documentTypeId = type.Value });

    (_, JsonElement body, _) = await PatchRawAsync(bundle, "\"2\"", """{"documentTypeId":null}""");

    Assert.Equal("Kept", body.GetProperty("title").GetString());
    Assert.Equal(JsonValueKind.Null, body.GetProperty("documentType").ValueKind);
  }

  [Fact]
  public async Task Patch_ArchivedTypeOrTooLongTitle_Returns400WithTheMessage()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    Identity archived = await AddTypeAsync("Retired", archived: true);

    (HttpStatusCode typeStatus, JsonElement typeBody, _) = await PatchAsync(bundle, "\"1\"", new { documentTypeId = archived.Value });
    (HttpStatusCode titleStatus, JsonElement titleBody, _) = await PatchAsync(bundle, "\"1\"", new { title = new string('a', TitleRules.MaxLength + 1) });

    Assert.Equal((HttpStatusCode.BadRequest, BundlePropertiesService.BadDocumentTypeMessage), (typeStatus, typeBody.GetProperty("detail").GetString()));
    Assert.Equal(HttpStatusCode.BadRequest, titleStatus);
    Assert.Contains("200", titleBody.GetProperty("detail").GetString(), StringComparison.Ordinal);
  }

  [Theory]
  [InlineData(AccessLevel.Read, HttpStatusCode.Forbidden)]
  [InlineData(null, HttpStatusCode.NotFound)]
  public async Task Patch_WithoutWrite_IsRefused(AccessLevel? level, HttpStatusCode expected)
  {
    Identity bundle = await SeedBundleAsync(level);

    (HttpStatusCode status, _, _) = await PatchAsync(bundle, "\"1\"", new { title = "x" });

    Assert.Equal(expected, status);
  }

  [Fact]
  public async Task Patch_ChangedBySomeoneElse_ShowsTheirNameNotYou()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write, alsoOther: true);
    await PatchAsync(bundle, "\"1\"", new { title = "By user" });

    (_, JsonElement body, _) = await SendAsync(HttpMethod.Get, DetailsPath(bundle), OtherToken());

    string? changedBy = body.GetProperty("propertiesChangedBy").GetString();
    Assert.False(string.IsNullOrEmpty(changedBy));
    Assert.NotEqual(BundlePropertiesEndpoints.YouName, changedBy);
  }

  [Fact]
  public async Task TagPutAndDelete_WriteAccess_PutReturns204DeleteReturnsTheCallersLevelAndShowInTheDetails()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    Identity tag = await AddTagAsync("Urgent", archived: false);

    (HttpStatusCode put, _, _) = await SendAsync(HttpMethod.Put, TagPath(bundle, tag), UserToken());
    (HttpStatusCode putAgain, _, _) = await SendAsync(HttpMethod.Put, TagPath(bundle, tag), UserToken());
    (_, JsonElement tagged, _) = await SendAsync(HttpMethod.Get, DetailsPath(bundle), UserToken());
    (HttpStatusCode delete, JsonElement removed, _) = await SendAsync(HttpMethod.Delete, TagPath(bundle, tag), UserToken());
    (_, JsonElement untagged, _) = await SendAsync(HttpMethod.Get, DetailsPath(bundle), UserToken());

    Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.OK), (put, putAgain, delete));
    Assert.Equal(("write", true), (removed.GetProperty("callerLevel").GetString(), removed.GetProperty("canUndo").GetBoolean()));
    JsonElement shown = Assert.Single(tagged.GetProperty("tags").EnumerateArray());
    Assert.Equal((tag.Value, true), (shown.GetProperty("id").GetGuid(), shown.GetProperty("canRemove").GetBoolean()));
    Assert.Empty(untagged.GetProperty("tags").EnumerateArray());
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.Equal(1, await db.OutboxMessages.CountAsync(m => m.Type == OutboxMessageTypes.BundleTagged && m.Payload.Contains(tag.Value.ToString()), TestContext.Current.CancellationToken));
      Assert.Equal(1, await db.OutboxMessages.CountAsync(m => m.Type == OutboxMessageTypes.BundleUntagged && m.Payload.Contains(tag.Value.ToString()), TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task TagPut_Refusals_ReturnTheirCodes()
  {
    Identity writable = await SeedBundleAsync(AccessLevel.Write);
    Identity readOnly = await SeedBundleAsync(AccessLevel.Read);
    Identity hidden = await SeedBundleAsync(null);
    Identity tag = await AddTagAsync("Checked", archived: false);
    Identity archived = await AddTagAsync("Gone", archived: true);

    (HttpStatusCode unknownTag, JsonElement unknownBody, _) = await SendAsync(HttpMethod.Put, TagPath(writable, Identity.FromGuid(Guid.NewGuid())), UserToken());
    (HttpStatusCode archivedTag, _, _) = await SendAsync(HttpMethod.Put, TagPath(writable, archived), UserToken());
    (HttpStatusCode forbidden, JsonElement forbiddenBody, _) = await SendAsync(HttpMethod.Put, TagPath(readOnly, tag), UserToken());
    (HttpStatusCode notFound, _, _) = await SendAsync(HttpMethod.Put, TagPath(hidden, tag), UserToken());

    Assert.Equal((HttpStatusCode.NotFound, BundlePropertiesEndpoints.TagNotFoundDetail), (unknownTag, unknownBody.GetProperty("detail").GetString()));
    Assert.Equal(HttpStatusCode.BadRequest, archivedTag);
    Assert.Equal((HttpStatusCode.Forbidden, TagChangePolicy.ReadOnlyReason), (forbidden, forbiddenBody.GetProperty("detail").GetString()));
    Assert.Equal(HttpStatusCode.NotFound, notFound);
  }

  [Fact]
  public async Task Addable_WriteAccess_ListsActiveTagsNotOnTheBundle()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    Identity on = await AddTagAsync("Applied", archived: false);
    Identity off = await AddTagAsync("Free", archived: false);
    Identity archived = await AddTagAsync("Old", archived: true);
    await TagDirectlyAsync(bundle, on);

    (HttpStatusCode status, JsonElement body, _) = await SendAsync(HttpMethod.Get, AddablePath(bundle), UserToken());

    Assert.Equal(HttpStatusCode.OK, status);
    List<Guid> ids = body.GetProperty("tags").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToList();
    Assert.Contains(off.Value, ids);
    Assert.Equal("tag", body.GetProperty("tags").EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == off.Value).GetProperty("kind").GetString());
    Assert.DoesNotContain(on.Value, ids);
    Assert.DoesNotContain(archived.Value, ids);
    Assert.Equal(JsonValueKind.Null, body.GetProperty("reason").ValueKind);
    Assert.True(body.GetProperty("canCreate").GetBoolean());
  }

  [Fact]
  public async Task Addable_ReadOnly_IsEmptyWithNotAllowed()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Read);
    await AddTagAsync("Visible", archived: false);

    (_, JsonElement body, _) = await SendAsync(HttpMethod.Get, AddablePath(bundle), UserToken());

    Assert.Empty(body.GetProperty("tags").EnumerateArray());
    Assert.Equal(AddableTagsResponse.NotAllowed, body.GetProperty("reason").GetString());
    Assert.False(body.GetProperty("canCreate").GetBoolean());
  }

  [Fact]
  public async Task Addable_HiddenBundle_Returns404()
  {
    Identity bundle = await SeedBundleAsync(null);

    (HttpStatusCode status, _, _) = await SendAsync(HttpMethod.Get, AddablePath(bundle), UserToken());

    Assert.Equal(HttpStatusCode.NotFound, status);
  }

  [Theory]
  [InlineData(0, 0, 0, true, AddableTagsResponse.NoTags)]
  [InlineData(0, 0, 0, false, AddableTagsResponse.NotAllowed)]
  [InlineData(3, 0, 0, false, AddableTagsResponse.NotAllowed)]
  [InlineData(1, 0, 0, true, AddableTagsResponse.NoTags)]
  [InlineData(3, 3, 0, true, AddableTagsResponse.AllApplied)]
  [InlineData(3, 3, 1, true, null)]
  public void ReasonFor_Counts_ReturnsTheReason(int active, int allowed, int addable, bool canCreate, string? expected)
  {
    Assert.Equal(expected, AddableTagsResponse.ReasonFor(active, allowed, addable, canCreate));
  }

  [Theory]
  [InlineData(1, 1, -1)]
  [InlineData(1, 0, 1)]
  [InlineData(0, 1, 0)]
  public void ReasonFor_InconsistentCounts_Throws(int active, int allowed, int addable)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => AddableTagsResponse.ReasonFor(active, allowed, addable, canCreate: true));
  }

  private static string DetailsPath(Identity bundle) => "/api/bundles/" + Uri.EscapeDataString(bundle.ToString());

  private static string PropertiesPath(Identity bundle) => DetailsPath(bundle) + "/properties";

  private static string TagPath(Identity bundle, Identity tag) => DetailsPath(bundle) + "/tags/" + Uri.EscapeDataString(tag.ToString());

  private static string AddablePath(Identity bundle) => DetailsPath(bundle) + "/tags/addable";

  private string UserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private string OtherToken() => TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(TestTokens.OtherUserSubject, "other", []));

  // A bundle the dev user holds at the level (none when null); the other user may read it too when asked.
  private async Task<Identity> SeedBundleAsync(AccessLevel? level, bool alsoOther = false)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken), CreatedAt, _factory.DevUserId);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Bundles.Add(bundle);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, level is null ? "user_someone-else" : _factory.DevUserToken, level ?? AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      if (alsoOther)
      {
        db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, _factory.OtherUserToken, AccessLevel.Read, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      }

      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return bundle.Id;
  }

  private async Task<Identity> AddTypeAsync(string name, bool archived)
  {
    DocumentType type = DocumentType.Create(Identity.FromGuid(Guid.NewGuid()), UniqueName(name), null, CreatedAt, _factory.DevUserId);
    if (archived)
    {
      type.Archive(CreatedAt);
    }

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.DocumentTypes.Add(type);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return type.Id;
  }

  private async Task<Identity> AddTagAsync(string name, bool archived)
  {
    Tag tag = Tag.Create(Identity.FromGuid(Guid.NewGuid()), UniqueName(name), TagColor.Teal, null, CreatedAt, _factory.DevUserId);
    if (archived)
    {
      tag.Archive(CreatedAt);
    }

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Tags.Add(tag);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return tag.Id;
  }

  private async Task TagDirectlyAsync(Identity bundle, Identity tag)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.BundleTags.Add(BundleTag.Create(bundle, tag, CreatedAt, _factory.DevUserId));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
  }

  private static string UniqueName(string prefix) => prefix + " " + Guid.NewGuid().ToString("N")[..8];

  private Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> PatchAsync(Identity bundle, string? ifMatch, object body) =>
    PatchRawAsync(bundle, ifMatch, JsonSerializer.Serialize(body));

  private Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> PatchRawAsync(Identity bundle, string? ifMatch, string json) =>
    SendAsync(HttpMethod.Patch, PropertiesPath(bundle), UserToken(), new StringContent(json, Encoding.UTF8, "application/json"), ifMatch);

  private async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> SendAsync(HttpMethod method, string path, string token, HttpContent? content = null, string? ifMatch = null)
  {
    using (HttpRequestMessage request = new(method, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      if (ifMatch is not null)
      {
        request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
      }

      request.Content = content;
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