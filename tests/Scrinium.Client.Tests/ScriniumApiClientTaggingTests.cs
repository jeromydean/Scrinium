using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: the client's calls for Access tags: the DELETE answer, the effect questions, the list everyone
// sees, removing hand-off rows and "Routed to me".
public sealed class ScriniumApiClientTaggingTests
{
  private static readonly Uri Api = new("http://api.test/");
  private static readonly Guid BundleId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid TagId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1");

  private const string EffectJson = """
    {"lines":[{"kind":"caller_loses","text":"You will lose Write on this document","aboutCaller":true,"groupName":null,"level":"write","documents":1},
              {"kind":"keeps","text":"Engineering keeps Read","aboutCaller":false,"groupName":"Engineering","level":"read","documents":1}]}
    """;

  [Fact]
  public async Task RemoveBundleTagAsync_BodyWithLevel_ReturnsTheCallersLevelAndUndo()
  {
    RecordingHttpMessageHandler handler = new("""{"callerLevel":"read","canUndo":false}""");

    TagRemoval? removal = await Client(handler).RemoveBundleTagAsync(BundleId, TagId, TestContext.Current.CancellationToken);

    Assert.Equal(new TagRemoval(AccessLevels.Read, false), removal);
    Assert.Equal(HttpMethod.Delete, handler.Requests[0].Method);
  }

  [Fact]
  public async Task RemoveBundleTagAsync_NullLevel_ReturnsNoLevel()
  {
    RecordingHttpMessageHandler handler = new("""{"callerLevel":null,"canUndo":false}""");

    TagRemoval? removal = await Client(handler).RemoveBundleTagAsync(BundleId, TagId, TestContext.Current.CancellationToken);

    Assert.NotNull(removal);
    Assert.Null(removal.CallerLevel);
  }

  [Fact]
  public async Task RemoveBundleTagAsync_NoContent_ReturnsNull()
  {
    RecordingHttpMessageHandler handler = new(string.Empty, HttpStatusCode.NoContent);

    Assert.Null(await Client(handler).RemoveBundleTagAsync(BundleId, TagId, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(true, "add")]
  [InlineData(false, "remove")]
  public async Task GetTagEffectAsync_Change_AsksTheEffectPathAndReadsTheLines(bool add, string change)
  {
    RecordingHttpMessageHandler handler = new(EffectJson);

    IReadOnlyList<AccessTagEffectLine> lines = await Client(handler).GetTagEffectAsync(BundleId, TagId, add, TestContext.Current.CancellationToken);

    Assert.Equal(
      "/api/bundles/0198a3b4-0000-7000-8000-0000000000c1/tags/0198a3b4-0000-7000-8000-0000000000a1/effect?change=" + change,
      handler.Requests[0].Uri.PathAndQuery);
    Assert.Equal(2, lines.Count);
    Assert.True(lines[0].AboutCaller);
    Assert.Equal("Engineering keeps Read", lines[1].Text);
  }

  [Fact]
  public async Task GetBulkTagEffectAsync_Change_PostsTheIdsAndReadsTheLines()
  {
    RecordingHttpMessageHandler handler = new(EffectJson);

    IReadOnlyList<AccessTagEffectLine> lines = await Client(handler).GetBulkTagEffectAsync([BundleId], [TagId], [], TestContext.Current.CancellationToken);

    Assert.Equal((HttpMethod.Post, "/api/bundles/tags/effect"), (handler.Requests[0].Method, handler.Requests[0].Uri.AbsolutePath));
    JsonNode body = JsonNode.Parse(handler.Requests[0].Body!)!; // The client always sends a body here.
    Assert.Equal(BundleId.ToString(), body["bundleIds"]![0]!.GetValue<string>());
    Assert.Equal(TagId.ToString(), body["add"]![0]!.GetValue<string>());
    Assert.Equal(2, lines.Count);
  }

  [Fact]
  public async Task GetAccessTagsAsync_List_ReadsGrantsAndDelegation()
  {
    RecordingHttpMessageHandler handler = new("""
      [{"id":"0198a3b4-0000-7000-8000-0000000000a1","name":"Coding","color":"teal","description":null,
        "grants":[{"groupId":"0198a3b4-0000-7000-8000-0000000000e1","groupName":"Engineering","level":"write","keepReadAfterHandOff":true}],
        "mayAdd":false,"mayRemove":true}]
      """);

    MetadataList<AccessTagSummary>? list = await Client(handler).GetAccessTagsAsync(null, TestContext.Current.CancellationToken);

    Assert.Equal("/api/access-tags", handler.Requests[0].Uri.AbsolutePath);
    AccessTagSummary tag = Assert.Single(list!.Items); // The handler answers 200, so a list arrives.
    Assert.Equal(("Coding", false, true), (tag.Name, tag.MayAdd, tag.MayRemove));
    Assert.Equal(new AccessTagGrant(Guid.Parse("0198a3b4-0000-7000-8000-0000000000e1"), "Engineering", "write", true), tag.Grants[0]);
  }

  [Fact]
  public async Task UpdateBundleAccessAsync_RemoveRows_SendsThemWithTheEntries()
  {
    RecordingHttpMessageHandler handler = new("""{"entries":[]}""");
    Guid row = Guid.Parse("0198a3b4-0000-7000-8000-0000000000f1");

    await Client(handler).UpdateBundleAccessAsync(BundleId, [], [], [row], TestContext.Current.CancellationToken);

    JsonNode body = JsonNode.Parse(handler.Requests[0].Body!)!; // The client always sends a body here.
    Assert.Equal(HttpMethod.Put, handler.Requests[0].Method);
    Assert.Equal(row.ToString(), body["removeRows"]![0]!.GetValue<string>());
  }

  [Fact]
  public async Task SearchAsync_RoutedToMe_AddsTheParameter()
  {
    RecordingHttpMessageHandler handler = new("""{"total":0,"offset":0,"limit":10,"hits":[]}""");

    await Client(handler).SearchAsync(string.Empty, new SearchFilters { RoutedToMe = true }, SearchSort.Relevance, 0, 10, TestContext.Current.CancellationToken);

    Assert.Contains("routedToMe=true", handler.Requests[0].Uri.Query, StringComparison.Ordinal);
  }

  [Fact]
  public async Task SearchAsync_NotRoutedToMe_LeavesTheParameterOut()
  {
    RecordingHttpMessageHandler handler = new("""{"total":0,"offset":0,"limit":10,"hits":[]}""");

    await Client(handler).SearchAsync(string.Empty, SearchFilters.None, SearchSort.Relevance, 0, 10, TestContext.Current.CancellationToken);

    Assert.DoesNotContain("routedToMe", handler.Requests[0].Uri.Query, StringComparison.Ordinal);
  }

  private static ScriniumApiClient Client(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, new FakeTimeProvider());
}