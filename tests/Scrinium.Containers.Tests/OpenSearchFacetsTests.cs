using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Containers.Tests;

// The facets request (POC-6, SEARCH-4) on a real node, through OpenSearchSearchService.GetFacetsAsync: counts are
// distinct bundles, each facet leaves out its own filter, "No type" and "Routed to me", top N plus selected values,
// and the uploads histogram in the caller's time zone. The tests share an index; each writes its own bundles under
// its own token, so it sees only them.
public sealed class OpenSearchFacetsTests
{
  private static readonly DateTimeOffset Noon = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
  private static readonly UploadHistogramSpan December = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 30), HistogramInterval.Day);

  private readonly OpenSearchFixture _openSearch;
  private readonly string _token = "user_facets-" + Guid.NewGuid().ToString("N")[..12];
  private readonly string _typeA = Guid.NewGuid().ToString("D");
  private readonly string _typeB = Guid.NewGuid().ToString("D");
  private readonly string _tagX = Guid.NewGuid().ToString("D");
  private readonly string _tagY = Guid.NewGuid().ToString("D");
  private string _index = string.Empty;

  public OpenSearchFacetsTests(OpenSearchFixture openSearch)
  {
    _openSearch = openSearch;
  }

  [ContainerFact]
  public async Task GetFacetsAsync_ThreePageBundle_CountedOnce()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [
          new RawBundle(_token, _typeA, [_tagX], "p-1", Noon, Pages: 3),
          new RawBundle(_token, _typeA, [_tagX], "p-1", Noon),
        ], ct);

      SheetFacetResult result = await TestSearchService.Create(client, _index).GetFacetsAsync(Request(), [_token], ct);

      Assert.Contains(new FacetCount(_typeA, 2), result.DocumentTypes);
      Assert.Contains(new FacetCount("application/pdf", 2), result.FileTypes);
      Assert.Equal([new FacetCount(_tagX, 2)], result.Tags);
      Assert.Equal([new FacetCount("p-1", 2)], result.Uploaders);
    }
  }

  [ContainerFact]
  public async Task GetFacetsAsync_TypeSelected_KeepsTheOtherTypesCountAndNarrowsTheTags()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [
          new RawBundle(_token, _typeA, [_tagX], "p-1", Noon),
          new RawBundle(_token, _typeA, [_tagY], "p-1", Noon),
          new RawBundle(_token, _typeB, [_tagY], "p-1", Noon),
        ], ct);

      SheetSearchFilters filters = new() { DocumentTypeIds = [Guid.Parse(_typeA)] };
      SheetFacetResult result = await TestSearchService.Create(client, _index).GetFacetsAsync(Request(filters), [_token], ct);

      Assert.Contains(new FacetCount(_typeA, 2), result.DocumentTypes);
      Assert.Contains(new FacetCount(_typeB, 1), result.DocumentTypes);
      Assert.Equal([new FacetCount(_tagX, 1), new FacetCount(_tagY, 1)], result.Tags.OrderBy(t => t.Value == _tagX ? 0 : 1));
      Assert.Equal([new FacetCount("p-1", 2)], result.Uploaders);
    }
  }

  [ContainerFact]
  public async Task GetFacetsAsync_UntypedBundles_CountedAsNoTypeAndFilterable()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [
          new RawBundle(_token, null, [], "p-1", Noon, ContentType: "image/png"),
          new RawBundle(_token, null, [], "p-1", Noon, ContentType: "image/png"),
          new RawBundle(_token, _typeA, [], "p-1", Noon),
        ], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);

      SheetFacetResult all = await service.GetFacetsAsync(Request(), [_token], ct);
      SheetFacetResult untyped = await service.GetFacetsAsync(Request(new SheetSearchFilters { IncludeUntyped = true }), [_token], ct);

      Assert.Equal(new FacetCount(null, 2), all.DocumentTypes[^1]);
      Assert.Contains(new FacetCount(_typeA, 1), untyped.DocumentTypes);
      Assert.Equal([new FacetCount("image/png", 2)], untyped.FileTypes);
    }
  }

  [ContainerFact]
  public async Task GetFacetsAsync_RoutedTags_CountsTheRoutedBundles()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [
          new RawBundle(_token, _typeA, [_tagX], "p-1", Noon),
          new RawBundle(_token, _typeB, [_tagX, _tagY], "p-1", Noon),
          new RawBundle(_token, _typeB, [], "p-1", Noon),
        ], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      Guid routed = Guid.Parse(_tagX);

      SheetFacetResult off = await service.GetFacetsAsync(Request() with { RoutedCountTagIds = [routed] }, [_token], ct);
      SheetFacetResult on = await service.GetFacetsAsync(
        Request(new SheetSearchFilters { RoutedToMe = true, RoutedTagIds = [routed] }) with { RoutedCountTagIds = [routed] }, [_token], ct);
      SheetFacetResult none = await service.GetFacetsAsync(Request(), [_token], ct);

      Assert.Equal(2, off.RoutedToMe);
      Assert.Contains(new FacetCount(_typeB, 2), off.DocumentTypes);
      Assert.Equal(2, on.RoutedToMe);
      Assert.Contains(new FacetCount(_typeB, 1), on.DocumentTypes);
      Assert.Null(none.RoutedToMe);
    }
  }

  [ContainerFact]
  public async Task GetFacetsAsync_TopOneAndASelectedTagOutsideIt_BothCounted()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      string tagZ = Guid.NewGuid().ToString("D");
      await RawSheets.WriteAsync(client, _index,
        [
          new RawBundle(_token, _typeA, [_tagX], "p-1", Noon),
          new RawBundle(_token, _typeA, [_tagX, _tagY], "p-2", Noon),
          new RawBundle(_token, _typeA, [_tagX, _tagY], "p-2", Noon),
          new RawBundle(_token, _typeA, [tagZ], "p-3", Noon),
        ], ct);

      SheetFacetRequest request = Request(new SheetSearchFilters { TagIds = [Guid.Parse(tagZ)] }) with { TagLimit = 1, UploaderLimit = 1, CallerPrincipalId = "p-3" };
      SheetFacetResult result = await TestSearchService.Create(client, _index).GetFacetsAsync(request, [_token], ct);

      Assert.Equal([new FacetCount(_tagX, 3), new FacetCount(tagZ, 1)], result.Tags);
      // The tag filter narrows the uploaders to p-3, who is also the caller: listed once.
      Assert.Equal([new FacetCount("p-3", 1)], result.Uploaders);
    }
  }

  [ContainerFact]
  public async Task GetFacetsAsync_BerlinTimeZone_AnUploadAt2330UtcCountsOnTheNextDayWithEmptyDaysAsZero()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [
          new RawBundle(_token, _typeA, [], "p-1", new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero), Pages: 2),
        ], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      UploadHistogramSpan threeDays = new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 3), HistogramInterval.Day);

      SheetFacetResult berlin = await service.GetFacetsAsync(Request() with { TimeZoneId = "Europe/Berlin", Histogram = threeDays }, [_token], ct);
      SheetFacetResult utc = await service.GetFacetsAsync(Request() with { Histogram = threeDays }, [_token], ct);

      Assert.Equal(
        [new HistogramBucket(new DateOnly(2026, 12, 1), 0), new HistogramBucket(new DateOnly(2026, 12, 2), 1), new HistogramBucket(new DateOnly(2026, 12, 3), 0)],
        berlin.Uploaded.Buckets);
      Assert.Equal(
        [new HistogramBucket(new DateOnly(2026, 12, 1), 1), new HistogramBucket(new DateOnly(2026, 12, 2), 0), new HistogramBucket(new DateOnly(2026, 12, 3), 0)],
        utc.Uploaded.Buckets);
    }
  }

  [ContainerFact]
  public async Task GetFacetsAsync_UploadsOutsideTheSpan_NotBucketed()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [
          new RawBundle(_token, _typeA, [], "p-1", Noon),
          new RawBundle(_token, _typeA, [], "p-1", new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero)),
        ], ct);

      SheetFacetResult result = await TestSearchService.Create(client, _index).GetFacetsAsync(Request(), [_token], ct);

      Assert.Equal(30, result.Uploaded.Buckets.Count);
      Assert.Equal(1, result.Uploaded.Buckets.Sum(b => b.Count));
      Assert.Equal(1, result.Uploaded.Buckets.Single(b => b.Start == new DateOnly(2026, 12, 10)).Count);
      Assert.Contains(new FacetCount(_typeA, 2), result.DocumentTypes);
    }
  }

  [ContainerFact]
  public async Task GetFacetsAsync_RequestAsTheEndpointBuildsIt_EveryFacetAnswers()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [
          new RawBundle(_token, _typeA, [_tagX], "p-me", new DateTimeOffset(2026, 12, 8, 23, 30, 0, TimeSpan.Zero), Pages: 2),
          new RawBundle(_token, _typeB, [_tagY], "p-2", Noon, ContentType: "image/tiff"),
          new RawBundle(_token, null, [_tagX], "p-2", Noon),
        ], ct);
      Guid routed = Guid.Parse(_tagX);

      // What GET /api/search/facets?routedToMe=true&uploadedFrom=2026-12-01&tz=Europe/Berlin sends for a caller with one routed tag.
      SheetSearchFilters filters = new() { UploadedFrom = new DateOnly(2026, 12, 1), RoutedToMe = true, RoutedTagIds = [routed] };
      SheetFacetRequest request = new(string.Empty, filters, "Europe/Berlin", UploadHistogramSpan.For(filters.UploadedFrom, null, new DateOnly(2026, 12, 12)), 10, 10, "p-me")
      {
        RoutedCountTagIds = [routed],
      };
      SheetFacetResult result = await TestSearchService.Create(client, _index).GetFacetsAsync(request, [_token], ct);

      Assert.Equal([new FacetCount(_typeA, 1), new FacetCount(null, 1)], result.DocumentTypes);
      Assert.Equal([new FacetCount("application/pdf", 2)], result.FileTypes);
      // The routed filter applies to the tag facet too, so the tagY bundle isn't counted.
      Assert.Equal([new FacetCount(_tagX, 2)], result.Tags);
      Assert.Equal([new FacetCount("p-2", 1), new FacetCount("p-me", 1)], result.Uploaders.OrderBy(u => u.Value, StringComparer.Ordinal));
      Assert.Equal(2, result.RoutedToMe);
      Assert.Equal(12, result.Uploaded.Buckets.Count);
      Assert.Equal(0, result.Uploaded.Buckets.Single(b => b.Start == new DateOnly(2026, 12, 8)).Count);
      Assert.Equal(1, result.Uploaded.Buckets.Single(b => b.Start == new DateOnly(2026, 12, 9)).Count);
      Assert.Equal(1, result.Uploaded.Buckets.Single(b => b.Start == new DateOnly(2026, 12, 10)).Count);
      Assert.True(result.TookMs >= 0);
    }
  }

  // Slice 4: a blank q counts type, tags and routed on anchor sheets; words matching every page ("page") count bundles
  // with cardinality. Over the same data both must give the same counts.
  [ContainerFact]
  public async Task GetFacetsAsync_AnchorAndCardinalityCounts_AreEqual()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      RawBundle mixed = new(_token, _typeA, [_tagX], "p-1", Noon, Pages: 2);
      await RawSheets.WriteAsync(client, _index,
        [
          mixed,
          mixed with { Uploader = "p-2", ContentType = "image/png", Pages = 3, Anchored = false },
          new RawBundle(_token, _typeA, [_tagX, _tagY], "p-2", Noon, Pages: 4),
          new RawBundle(_token, _typeB, [_tagY], "p-1", Noon),
          new RawBundle(_token, null, [], "p-3", Noon, Pages: 2, ContentType: "image/tiff"),
        ], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      Guid routed = Guid.Parse(_tagY);

      foreach (SheetSearchFilters filters in new[] { SheetSearchFilters.None, new SheetSearchFilters { DocumentTypeIds = [Guid.Parse(_typeA)] }, new SheetSearchFilters { TagIds = [Guid.Parse(_tagY)] } })
      {
        SheetFacetResult anchors = await service.GetFacetsAsync(Request(filters) with { RoutedCountTagIds = [routed] }, [_token], ct);
        SheetFacetResult bundles = await service.GetFacetsAsync(Request(filters) with { Query = "page", RoutedCountTagIds = [routed] }, [_token], ct);

        Assert.Equal(Sorted(bundles.DocumentTypes), Sorted(anchors.DocumentTypes));
        Assert.Equal(Sorted(bundles.Tags), Sorted(anchors.Tags));
        Assert.Equal(bundles.RoutedToMe, anchors.RoutedToMe);
        Assert.Equal(Sorted(bundles.FileTypes), Sorted(anchors.FileTypes));
      }

      SheetFacetResult all = await service.GetFacetsAsync(Request(), [_token], ct);
      Assert.Equal([new FacetCount(_typeA, 2), new FacetCount(_typeB, 1), new FacetCount(null, 1)], all.DocumentTypes.OrderBy(t => t.Value == _typeA ? 0 : t.Value == _typeB ? 1 : 2));
      Assert.Equal([new FacetCount(_tagX, 2), new FacetCount(_tagY, 2)], Sorted(all.Tags).OrderBy(t => t.Value == _tagX ? 0 : 1));
    }
  }

  // Slice 4: a content type filter splits a two-upload bundle (its anchor is the PDF), so the type facet falls back to
  // cardinality and still counts that bundle once, through its PNG sheets.
  [ContainerFact]
  public async Task GetFacetsAsync_ContentTypeFilterOnATwoUploadBundle_TypeFacetFallsBackAndCountsItOnce()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      RawBundle mixed = new(_token, _typeA, [_tagX], "p-1", Noon);
      await RawSheets.WriteAsync(client, _index,
        [
          mixed,
          mixed with { ContentType = "image/png", Pages = 2, Anchored = false },
          new RawBundle(_token, _typeA, [_tagX], "p-1", Noon, ContentType: "image/png"),
        ], ct);

      SheetFacetResult result = await TestSearchService.Create(client, _index).GetFacetsAsync(Request(new SheetSearchFilters { ContentTypes = ["image/png"] }), [_token], ct);

      Assert.Contains(new FacetCount(_typeA, 2), result.DocumentTypes);
      Assert.Equal([new FacetCount(_tagX, 2)], result.Tags);
      Assert.Equal([new FacetCount("application/pdf", 1), new FacetCount("image/png", 2)], Sorted(result.FileTypes));
    }
  }

  private static List<FacetCount> Sorted(IEnumerable<FacetCount> counts) => counts.OrderBy(c => c.Value ?? string.Empty, StringComparer.Ordinal).ToList();

  private static SheetFacetRequest Request(SheetSearchFilters? filters = null) =>
    new(string.Empty, filters ?? SheetSearchFilters.None, "UTC", December, 10, 10, null);

  private async Task<HttpClient> ClientAsync(CancellationToken ct)
  {
    OpenSearchTestIndex index = await _openSearch.IndexForAsync(GetType(), ct);
    _index = index.Name;
    HttpClient client = index.CreateClient();
    try
    {
      await new OpenSearchIndexInitializer(client, _index, TimeProvider.System).EnsureSchemaAsync(ct);
      return client;
    }
    catch
    {
      client.Dispose();
      throw;
    }
  }
}