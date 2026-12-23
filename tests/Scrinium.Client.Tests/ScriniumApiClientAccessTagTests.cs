using System.Net;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// POC-5b slice 2: the Access administrator's calls behind Settings → Access tags.
public sealed class ScriniumApiClientAccessTagTests
{
  private static readonly Uri Api = new("http://api.test/");
  private static readonly Guid TagId = Guid.Parse("0198a3b4-0000-7000-8000-000000000002");
  private static readonly Guid GroupId = Guid.Parse("0198a3b4-0000-7000-8000-000000000003");
  private const string TagPath = "http://api.test/api/admin/access-tags/0198a3b4-0000-7000-8000-000000000002";

  private const string TagJson = """
    {"id":"0198a3b4-0000-7000-8000-000000000002","name":"Coding review","color":"teal","description":null,"archived":false,
     "grants":[{"groupId":"0198a3b4-0000-7000-8000-000000000003","groupName":"Coding","level":"write","keepReadAfterHandOff":true}],
     "addedBy":[{"id":"0198a3b4-0000-7000-8000-000000000003","name":"Coding"}],"removedBy":[],
     "documents":500,"pendingDocuments":20,"createdAt":"2026-12-23T10:00:00+00:00","createdBy":"admin"}
    """;

  [Fact]
  public async Task GetAdminAccessTagsAsync_Answered_GetsTheListWithArchivedAndReadsGrantsAndDelegation()
  {
    RecordingHttpMessageHandler handler = new("[" + TagJson + "]");

    IReadOnlyList<AdminAccessTag> tags = await CreateClient(handler).GetAdminAccessTagsAsync(TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Get, "http://api.test/api/admin/access-tags?includeArchived=true"), (method, uri.AbsoluteUri));
    AdminAccessTag tag = Assert.Single(tags);
    Assert.Equal(new AccessTagGrant(GroupId, "Coding", "write", true), Assert.Single(tag.Grants));
    Assert.Equal(new GroupRef(GroupId, "Coding"), Assert.Single(tag.AddedBy));
    Assert.Empty(tag.RemovedBy);
    Assert.Equal((500, 20), (tag.Documents, tag.PendingDocuments));
  }

  [Fact]
  public async Task GetAdminAccessTagsAsync_TagWithoutGrants_ThrowsUnreadable()
  {
    RecordingHttpMessageHandler handler = new("""[{"id":"0198a3b4-0000-7000-8000-000000000002","name":"X","addedBy":[],"removedBy":[]}]""");

    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetAdminAccessTagsAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task CreateAccessTagAsync_Tag_PostsGrantsAndDelegation()
  {
    RecordingHttpMessageHandler handler = new(TagJson, HttpStatusCode.Created);
    AccessTagCreate tag = new("Coding review", "teal", "", [new AccessTagGrantChange(GroupId, "write", true)], [GroupId], []);

    await CreateClient(handler).CreateAccessTagAsync(tag, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, "http://api.test/api/admin/access-tags"), (method, uri.AbsoluteUri));
    Assert.Equal("""
      {"name":"Coding review","color":"teal","description":"","grants":[{"groupId":"0198a3b4-0000-7000-8000-000000000003","level":"write","keepReadAfterHandOff":true}],"addedBy":["0198a3b4-0000-7000-8000-000000000003"],"removedBy":[]}
      """, body);
  }

  [Fact]
  public async Task ChangeAccessTagAsync_Change_PatchesNameColourAndDescription()
  {
    RecordingHttpMessageHandler handler = new(TagJson);

    await CreateClient(handler).ChangeAccessTagAsync(TagId, new ListEntryChange("Coding", "blue", "x"), TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Patch, TagPath), (method, uri.AbsoluteUri));
    Assert.Equal("""{"name":"Coding","color":"blue","description":"x"}""", body);
  }

  [Fact]
  public async Task ReplaceAccessTagGrantsAsync_Grants_PutsThem()
  {
    RecordingHttpMessageHandler handler = new(TagJson);

    await CreateClient(handler).ReplaceAccessTagGrantsAsync(TagId, [new AccessTagGrantChange(GroupId, "read", false)], TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Put, TagPath + "/grants"), (method, uri.AbsoluteUri));
    Assert.Equal("""{"grants":[{"groupId":"0198a3b4-0000-7000-8000-000000000003","level":"read","keepReadAfterHandOff":false}]}""", body);
  }

  [Fact]
  public async Task ReplaceAccessTagDelegatesAsync_Groups_PutsBothRights()
  {
    RecordingHttpMessageHandler handler = new(TagJson);

    await CreateClient(handler).ReplaceAccessTagDelegatesAsync(TagId, [], [GroupId], TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Put, TagPath + "/delegates"), (method, uri.AbsoluteUri));
    Assert.Equal("""{"addedBy":[],"removedBy":["0198a3b4-0000-7000-8000-000000000003"]}""", body);
  }

  [Theory]
  [InlineData("archive")]
  [InlineData("restore")]
  public async Task ArchiveAndRestoreAsync_Tag_PostsToItsAction(string action)
  {
    RecordingHttpMessageHandler handler = new(TagJson);
    ScriniumApiClient client = CreateClient(handler);

    _ = action == "archive"
      ? await client.ArchiveAccessTagAsync(TagId, TestContext.Current.CancellationToken)
      : await client.RestoreAccessTagAsync(TagId, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, TagPath + "/" + action), (method, uri.AbsoluteUri));
  }

  [Fact]
  public async Task DeleteAccessTagAsync_Used_ThrowsWithTheServersReason()
  {
    RecordingHttpMessageHandler handler = new("""{"detail":"Used by 500 documents; archive it instead."}""", HttpStatusCode.Conflict);

    ScriniumApiException error = await Assert.ThrowsAsync<ScriniumApiException>(() =>
      CreateClient(handler).DeleteAccessTagAsync(TagId, TestContext.Current.CancellationToken));

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Delete, TagPath), (method, uri.AbsoluteUri));
    Assert.Equal("Used by 500 documents; archive it instead.", error.Message);
  }

  [Fact]
  public async Task GetAccessTagImpactAsync_Answered_ReturnsTheDocumentCount()
  {
    RecordingHttpMessageHandler handler = new("""{"documents":500}""");

    int documents = await CreateClient(handler).GetAccessTagImpactAsync(TagId, TestContext.Current.CancellationToken);

    (_, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((TagPath + "/impact", 500), (uri.AbsoluteUri, documents));
  }

  [Fact]
  public async Task GetRoutingMapAsync_Answered_ReadsGroupsTagsAndCells()
  {
    RecordingHttpMessageHandler handler = new("""
      {"groups":[{"id":"0198a3b4-0000-7000-8000-000000000003","name":"Coding"}],
       "tags":[{"id":"0198a3b4-0000-7000-8000-000000000002","name":"Coding review","color":"teal","description":null,"archived":false,"kind":"access"}],
       "cells":[{"groupId":"0198a3b4-0000-7000-8000-000000000003","tagId":"0198a3b4-0000-7000-8000-000000000002","adds":true,"removes":false,"gets":"write","keepsRead":true}]}
      """);

    RoutingMap map = await CreateClient(handler).GetRoutingMapAsync(TestContext.Current.CancellationToken);

    (_, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal("http://api.test/api/admin/access-tags/routing-map", uri.AbsoluteUri);
    Assert.Equal(new GroupRef(GroupId, "Coding"), Assert.Single(map.Groups));
    Assert.Equal("Coding review", Assert.Single(map.Tags).Name);
    Assert.Equal(new RoutingMapCell(GroupId, TagId, true, false, "write", true), Assert.Single(map.Cells));
  }

  [Fact]
  public async Task SearchGroupsAsync_Query_AsksForGroupsOnly()
  {
    RecordingHttpMessageHandler handler = new("""[{"id":"0198a3b4-0000-7000-8000-000000000003","kind":"group","displayName":"Coding"}]""");

    IReadOnlyList<PrincipalSummary> groups = await CreateClient(handler).SearchGroupsAsync("cod", 20, TestContext.Current.CancellationToken);

    (_, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal("http://api.test/api/principals?kinds=group&limit=20&query=cod", uri.AbsoluteUri);
    Assert.Equal(new PrincipalSummary(GroupId, "group", "Coding"), Assert.Single(groups));
  }

  private static ScriniumApiClient CreateClient(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, new FakeTimeProvider());
}