using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// SEARCH-23: the exclude… parameters, tagMode and tag=none in the API client.
public sealed class ScriniumApiClientExclusionTests
{
  private const string EmptyFacets = """{"documentTypes":[],"fileTypes":[],"tags":[],"uploadedBy":[],"routedToMe":null,"uploaded":{"interval":"day","buckets":[]},"untagged":7,"tookMs":3}""";
  private static readonly Guid TagId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1");
  private static readonly Guid TypeId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000b1");
  private static readonly Guid StatusId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1");
  private static readonly SearchFilters EveryExclusion = new()
  {
    Excluded = new SearchExclusions
    {
      ContentTypes = ["image/png"],
      AuthorNames = ["Diaz & Co"],
      UploadedBy = ["p-1", "p-2"],
      DocumentTypeIds = [TypeId],
      Untyped = true,
      TagIds = [TagId],
      Untagged = true,
      StatusIds = [StatusId],
      StatusCategories = [StatusCategories.Done],
      NoStatus = true,
      AssignedTo = ["p-3"],
      Unassigned = true,
    },
  };

  private static readonly string[] EveryExclusionQuery =
  [
    "excludeAssignedTo=none",
    "excludeAssignedTo=p-3",
    "excludeAuthorName=Diaz%20%26%20Co",
    "excludeContentType=image%2Fpng",
    "excludeDocumentType=" + TypeId,
    "excludeDocumentType=none",
    "excludeStatus=" + StatusId,
    "excludeStatus=none",
    "excludeStatusCategory=done",
    "excludeTag=" + TagId,
    "excludeTag=none",
    "excludeUploadedBy=p-1",
    "excludeUploadedBy=p-2",
  ];

  [Fact]
  public async Task SearchAsync_EveryLeftOutValue_IsSentAsAnExcludeParameter()
  {
    RecordingHttpMessageHandler handler = new("""{"total":0,"from":0,"size":50,"hits":[]}""");

    await Client(handler).SearchAsync("", EveryExclusion, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);

    Assert.Equal(EveryExclusionQuery, ExcludeParts(handler));
  }

  [Fact]
  public async Task GetSearchFacetsAsync_EveryLeftOutValue_IsSentAndUntaggedIsRead()
  {
    RecordingHttpMessageHandler handler = new(EmptyFacets);

    SearchFacets facets = await Client(handler).GetSearchFacetsAsync("", EveryExclusion, new FacetLimits(10, 10, 10), TestContext.Current.CancellationToken);

    Assert.Equal(EveryExclusionQuery, ExcludeParts(handler));
    Assert.Equal(7, facets.Untagged);
  }

  [Fact]
  public async Task SearchAsync_AllTags_SendsTagModeAll()
  {
    string[] parts = await SentAsync(new SearchFilters { TagIds = [TagId], AllTags = true });

    Assert.Contains("tag=" + TagId, parts);
    Assert.Contains("tagMode=all", parts);
  }

  [Fact]
  public async Task SearchAsync_NoTags_SendsTagNone() =>
    Assert.Contains("tag=none", await SentAsync(new SearchFilters { IncludeUntagged = true }));

  [Fact]
  public async Task SearchAsync_NoFilters_SendsNoTagModeAndNoExclusion()
  {
    string[] parts = await SentAsync(SearchFilters.None);

    Assert.DoesNotContain(parts, p => p.StartsWith("tag", StringComparison.Ordinal) || p.StartsWith("exclude", StringComparison.Ordinal));
  }

  private static async Task<string[]> SentAsync(SearchFilters filters)
  {
    RecordingHttpMessageHandler handler = new("""{"total":0,"from":0,"size":50,"hits":[]}""");
    await Client(handler).SearchAsync("", filters, SearchSort.Relevance, 0, 50, TestContext.Current.CancellationToken);
    return Parts(handler);
  }

  private static string[] Parts(RecordingHttpMessageHandler handler) =>
    Assert.Single(handler.Requests).Uri.Query.TrimStart('?').Split('&');

  private static string[] ExcludeParts(RecordingHttpMessageHandler handler) =>
    [.. Parts(handler).Where(p => p.StartsWith("exclude", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

  private static ScriniumApiClient Client(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = new Uri("http://api.test/") }, new FakeTimeProvider());
}