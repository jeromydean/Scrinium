using System.Net;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// POC-5 slice 6: the Records manager's list calls behind Settings → Tags and Document types.
public sealed class ScriniumApiClientAdminListTests
{
  private static readonly Uri Api = new("http://api.test/");
  private static readonly Guid TagId = Guid.Parse("0198a3b4-0000-7000-8000-000000000002");

  private const string TagJson = """
    {"id":"0198a3b4-0000-7000-8000-000000000002","name":"Finance","color":"teal","description":"Money","archived":false,
     "documents":12,"createdAt":"2026-12-23T10:00:00+00:00","createdBy":"admin"}
    """;

  private const string TypeJson = """
    {"id":"0198a3b4-0000-7000-8000-000000000002","name":"Contract","description":null,"archived":true,
     "documents":0,"createdAt":"2026-12-23T10:00:00+00:00","createdBy":null}
    """;

  [Theory]
  [InlineData(MetadataListKind.Tags, "http://api.test/api/admin/tags?includeArchived=true")]
  [InlineData(MetadataListKind.DocumentTypes, "http://api.test/api/admin/document-types?includeArchived=true")]
  public async Task GetAdminListAsync_Kind_GetsItsListWithArchived(MetadataListKind kind, string expected)
  {
    RecordingHttpMessageHandler handler = new("[" + TagJson + "]");

    IReadOnlyList<AdminListEntry> entries = await CreateClient(handler).GetAdminListAsync(kind, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Get, expected), (method, uri.AbsoluteUri));
    Assert.Equal(new AdminListEntry(TagId, "Finance", "teal", "Money", false, 12, new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero), "admin"), Assert.Single(entries));
  }

  [Fact]
  public async Task GetAdminListAsync_EntryWithoutName_ThrowsUnreadable()
  {
    RecordingHttpMessageHandler handler = new("""[{"id":"0198a3b4-0000-7000-8000-000000000002","documents":0}]""");

    await Assert.ThrowsAsync<ScriniumApiException>(() => CreateClient(handler).GetAdminListAsync(MetadataListKind.Tags, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task CreateAdminListEntryAsync_Tag_PostsNameColourAndDescription()
  {
    RecordingHttpMessageHandler handler = new(TagJson, HttpStatusCode.Created);

    AdminListEntry created = await CreateClient(handler).CreateAdminListEntryAsync(MetadataListKind.Tags, new ListEntryChange("Finance", "teal", "Money"), TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, "http://api.test/api/admin/tags"), (method, uri.AbsoluteUri));
    Assert.Equal("""{"name":"Finance","color":"teal","description":"Money"}""", body);
    Assert.Equal("Finance", created.Name);
  }

  [Fact]
  public async Task CreateAdminListEntryAsync_DocumentType_LeavesTheColourOut()
  {
    RecordingHttpMessageHandler handler = new(TypeJson, HttpStatusCode.Created);

    await CreateClient(handler).CreateAdminListEntryAsync(MetadataListKind.DocumentTypes, new ListEntryChange("Contract", "teal", ""), TestContext.Current.CancellationToken);

    (_, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal("http://api.test/api/admin/document-types", uri.AbsoluteUri);
    Assert.Equal("""{"name":"Contract","description":""}""", body);
  }

  [Fact]
  public async Task CreateAdminListEntryAsync_DuplicateName_ThrowsWithTheServersReason()
  {
    RecordingHttpMessageHandler handler = new("""{"detail":"Another entry already has this name (archived ones count too)."}""", HttpStatusCode.Conflict);

    ScriniumApiException error = await Assert.ThrowsAsync<ScriniumApiException>(() =>
      CreateClient(handler).CreateAdminListEntryAsync(MetadataListKind.Tags, new ListEntryChange("Finance", "teal", null), TestContext.Current.CancellationToken));

    Assert.Equal((HttpStatusCode?)HttpStatusCode.Conflict, error.StatusCode);
    Assert.Equal("Another entry already has this name (archived ones count too).", error.Message);
  }

  [Fact]
  public async Task ChangeAdminListEntryAsync_Tag_PatchesTheEntry()
  {
    RecordingHttpMessageHandler handler = new(TagJson);

    await CreateClient(handler).ChangeAdminListEntryAsync(MetadataListKind.Tags, TagId, new ListEntryChange("Money", "red", null), TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, string? body) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Patch, "http://api.test/api/admin/tags/0198a3b4-0000-7000-8000-000000000002"), (method, uri.AbsoluteUri));
    Assert.Equal("""{"name":"Money","color":"red","description":null}""", body);
  }

  [Theory]
  [InlineData(true, "http://api.test/api/admin/document-types/0198a3b4-0000-7000-8000-000000000002/archive")]
  [InlineData(false, "http://api.test/api/admin/document-types/0198a3b4-0000-7000-8000-000000000002/restore")]
  public async Task ArchiveAndRestore_DocumentType_PostToTheirPaths(bool archive, string expected)
  {
    RecordingHttpMessageHandler handler = new(TypeJson);
    ScriniumApiClient client = CreateClient(handler);

    AdminListEntry entry = archive
      ? await client.ArchiveAdminListEntryAsync(MetadataListKind.DocumentTypes, TagId, TestContext.Current.CancellationToken)
      : await client.RestoreAdminListEntryAsync(MetadataListKind.DocumentTypes, TagId, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Post, expected), (method, uri.AbsoluteUri));
    Assert.Null(entry.Color);
  }

  [Fact]
  public async Task DeleteAdminListEntryAsync_InUse_ThrowsWithTheServersReason()
  {
    RecordingHttpMessageHandler handler = new("""{"detail":"Used by 12 documents; archive it instead."}""", HttpStatusCode.Conflict);

    ScriniumApiException error = await Assert.ThrowsAsync<ScriniumApiException>(() =>
      CreateClient(handler).DeleteAdminListEntryAsync(MetadataListKind.Tags, TagId, TestContext.Current.CancellationToken));

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal((HttpMethod.Delete, "http://api.test/api/admin/tags/0198a3b4-0000-7000-8000-000000000002"), (method, uri.AbsoluteUri));
    Assert.Equal("Used by 12 documents; archive it instead.", error.Message);
  }

  private static ScriniumApiClient CreateClient(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, new FakeTimeProvider());
}