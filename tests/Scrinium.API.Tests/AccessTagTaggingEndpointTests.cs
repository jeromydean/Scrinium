using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Scrinium.API.Endpoints;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// POC-5b slice 3: tagging with Access tags through the API (delegation, the "what changes" lines, the DELETE body).
// The dev user is in the staff and contributors groups.
public sealed class AccessTagTaggingEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  private readonly ScriniumApiFactory _factory;

  public AccessTagTaggingEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task GetDetails_ReadAndRemoveDelegation_CanRemoveFollowsDelegation()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Read);
    Identity delegated = await AddAccessTagAsync(adders: [], removers: [_factory.StaffToken]);
    Identity managersOnly = await AddAccessTagAsync(adders: [], removers: []);
    await TagAsync(bundle, delegated);
    await TagAsync(bundle, managersOnly);

    (_, JsonElement body) = await SendAsync(HttpMethod.Get, BundlePath(bundle), UserToken());

    Dictionary<Guid, bool> canRemove = body.GetProperty("tags").EnumerateArray().ToDictionary(t => t.GetProperty("id").GetGuid(), t => t.GetProperty("canRemove").GetBoolean());
    Assert.Equal((true, false), (canRemove[delegated.Value], canRemove[managersOnly.Value]));
    Assert.All(body.GetProperty("tags").EnumerateArray(), t => Assert.Equal("access", t.GetProperty("kind").GetString()));
  }

  [Fact]
  public async Task Addable_ReadOnly_ListsOnlyTheAccessTagsTheCallersGroupsMayAdd()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Read);
    Identity delegated = await AddAccessTagAsync(adders: [_factory.ContributorsToken], removers: []);
    Identity managersOnly = await AddAccessTagAsync(adders: [], removers: []);

    (_, JsonElement body) = await SendAsync(HttpMethod.Get, BundlePath(bundle) + "/tags/addable", UserToken());

    List<Guid> ids = body.GetProperty("tags").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToList();
    Assert.Contains(delegated.Value, ids);
    Assert.DoesNotContain(managersOnly.Value, ids);
  }

  [Fact]
  public async Task PutTag_WriteWithoutDelegation_Returns403WithThePolicysReason()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Write);
    Identity tag = await AddAccessTagAsync(adders: [], removers: []);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Put, TagPath(bundle, tag), UserToken());

    Assert.Equal(HttpStatusCode.Forbidden, status);
    Assert.Equal("Only people with Manage on this document may add this tag.", body.GetProperty("detail").GetString());
  }

  [Fact]
  public async Task Effect_AddOnOneDocument_ReturnsTheLines()
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Manage);
    Identity tag = await AddAccessTagAsync(adders: [], removers: [], grantTo: _factory.StaffToken);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Get, TagPath(bundle, tag) + "/effect?change=add", UserToken());

    Assert.Equal(HttpStatusCode.OK, status);
    JsonElement line = Assert.Single(body.GetProperty("lines").EnumerateArray());
    Assert.Equal(("gets", "staff gets Write while this tag is on", false, 1), (line.GetProperty("kind").GetString(), line.GetProperty("text").GetString(), line.GetProperty("aboutCaller").GetBoolean(), line.GetProperty("documents").GetInt32()));
  }

  [Theory]
  [InlineData("?change=sideways", HttpStatusCode.BadRequest)]
  [InlineData("", HttpStatusCode.BadRequest)]
  public async Task Effect_BadChange_Returns400(string query, HttpStatusCode expected)
  {
    Identity bundle = await SeedBundleAsync(AccessLevel.Manage);
    Identity tag = await AddAccessTagAsync(adders: [], removers: []);

    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Get, TagPath(bundle, tag) + "/effect" + query, UserToken());

    Assert.Equal(expected, status);
  }

  [Fact]
  public async Task Effect_InvisibleBundle_Returns404()
  {
    Identity bundle = await SeedBundleAsync(null);
    Identity tag = await AddAccessTagAsync(adders: [], removers: []);

    (HttpStatusCode status, _) = await SendAsync(HttpMethod.Get, TagPath(bundle, tag) + "/effect?change=add", UserToken());

    Assert.Equal(HttpStatusCode.NotFound, status);
  }

  [Fact]
  public async Task BulkEffect_TwoDocuments_SumsTheLines()
  {
    Identity first = await SeedBundleAsync(AccessLevel.Manage);
    Identity second = await SeedBundleAsync(AccessLevel.Manage);
    Identity hidden = await SeedBundleAsync(null);
    Identity tag = await AddAccessTagAsync(adders: [], removers: [], grantTo: _factory.StaffToken);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Post, "/api/bundles/tags/effect", UserToken(), new BulkTagsRequest([first.Value, second.Value, hidden.Value], [tag.Value], []));

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal("staff gets Write on 2 documents", Assert.Single(body.GetProperty("lines").EnumerateArray()).GetProperty("text").GetString());
  }

  [Fact]
  public async Task DeleteTag_HandingOnTheirWrite_ReturnsTheCallersLevelAndNoUndo()
  {
    // The dev user reads the document directly and writes through the tag; staff may remove it, nobody may add it.
    Identity bundle = await SeedBundleAsync(AccessLevel.Read);
    Identity tag = await AddAccessTagAsync(adders: [], removers: [_factory.StaffToken], grantTo: _factory.ContributorsToken);
    await TagAsync(bundle, tag, granting: true);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Delete, TagPath(bundle, tag), UserToken());

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal(("read", false), (body.GetProperty("callerLevel").GetString(), body.GetProperty("canUndo").GetBoolean()));
  }

  [Fact]
  public async Task DeleteTag_LosingTheDocument_ReturnsANullLevel()
  {
    Identity bundle = await SeedBundleAsync(null);
    Identity tag = await AddAccessTagAsync(adders: [], removers: [_factory.StaffToken], grantTo: _factory.StaffToken);
    await TagAsync(bundle, tag, granting: true);

    (HttpStatusCode status, JsonElement body) = await SendAsync(HttpMethod.Delete, TagPath(bundle, tag), UserToken());

    Assert.Equal(HttpStatusCode.OK, status);
    Assert.Equal((JsonValueKind.Null, false), (body.GetProperty("callerLevel").ValueKind, body.GetProperty("canUndo").GetBoolean()));
  }

  private static string BundlePath(Identity bundle) => "/api/bundles/" + Uri.EscapeDataString(bundle.ToString());

  private static string TagPath(Identity bundle, Identity tag) => BundlePath(bundle) + "/tags/" + Uri.EscapeDataString(tag.ToString());

  private string UserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  // A bundle the dev user holds at the level (none when null: someone else holds Manage).
  private async Task<Identity> SeedBundleAsync(AccessLevel? level)
  {
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken), CreatedAt, _factory.DevUserId);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Bundles.Add(bundle);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, level is null ? "user_someone-else" : _factory.DevUserToken, level ?? AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return bundle.Id;
  }

  // An Access tag granting Write to grantTo (a group the dev user isn't in by default), with the given delegation.
  private async Task<Identity> AddAccessTagAsync(IReadOnlyList<string> adders, IReadOnlyList<string> removers, string? grantTo = null)
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());
    Tag tag = Tag.Create(id, "Route " + Guid.NewGuid().ToString("N")[..8], TagColor.Teal, null, CreatedAt, _factory.DevUserId, TagKind.Access);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.Tags.Add(tag);
      db.AccessTagGrants.Add(AccessTagGrant.Create(Identity.FromGuid(Guid.NewGuid()), id, grantTo ?? PrincipalTokens.ForGroup(Identity.FromGuid(Guid.NewGuid())), AccessLevel.Write, false, CreatedAt, _factory.DevUserId));
      db.AccessTagDelegations.AddRange(adders.Select(g => AccessTagDelegationEntry.Create(id, g, AccessTagRight.Add)));
      db.AccessTagDelegations.AddRange(removers.Select(g => AccessTagDelegationEntry.Create(id, g, AccessTagRight.Remove)));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return id;
  }

  // Puts the tag on the bundle, with its grant rows when granting.
  private async Task TagAsync(Identity bundle, Identity tag, bool granting = false)
  {
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.BundleTags.Add(BundleTag.Create(bundle, tag, CreatedAt, _factory.DevUserId));
      if (granting)
      {
        foreach (AccessTagGrant grant in db.AccessTagGrants.Where(g => g.TagId == tag).ToList())
        {
          db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle, new AccessEntry(grant.GroupToken, grant.Level, AclSource.TagGrant, grant.Id, tag), CreatedAt, null));
        }
      }

      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
  }

  private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string token, object? json = null)
  {
    using (HttpRequestMessage request = new(method, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      request.Content = json is null ? null : JsonContent.Create(json);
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