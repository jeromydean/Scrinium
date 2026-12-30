using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Containers.Tests;

// SEARCH-23 on a real node: values left out, Any / All for tags, "No tags", and the counts that go with them.
// Each test writes its own bundles under its own token.
public sealed class OpenSearchExclusionTests
{
  private static readonly DateTimeOffset Noon = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

  private readonly OpenSearchFixture _openSearch;
  private readonly string _token = "user_exclude-" + Guid.NewGuid().ToString("N")[..12];
  private readonly Guid _type = Guid.NewGuid();
  private readonly Guid _tagA = Guid.NewGuid();
  private readonly Guid _tagB = Guid.NewGuid();
  private readonly Guid _open = Guid.NewGuid();
  private readonly Guid _done = Guid.NewGuid();
  private readonly Guid _me = Guid.NewGuid();
  private string _index = string.Empty;

  public OpenSearchExclusionTests(OpenSearchFixture openSearch)
  {
    _openSearch = openSearch;
  }

  private SearchWorkContext Work => new(new DateOnly(2026, 12, 26), new Dictionary<Guid, StatusCategory> { [_open] = StatusCategory.New, [_done] = StatusCategory.Done });

  [ContainerFact]
  public async Task SearchSheetsAsync_EachExcludedFilter_LeavesOutItsDocuments()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      RawBundle full = Bundle(_tagA) with { DocumentType = _type.ToString(), Status = _done.ToString(), AssignedTo = _me.ToString(), FileMeta = ["author=Alex Morgan"] };
      RawBundle other = Bundle(_tagB) with { Status = _open.ToString(), Uploader = "p-2", ContentType = "image/png" };
      RawBundle bare = Bundle() with { Uploader = "p-3", ContentType = "image/tiff" };

      // Two uploads into one document: a PDF by p-1 and an image by p-4.
      RawBundle mixed = Bundle(_tagA, _tagB) with { DocumentType = Guid.NewGuid().ToString(), FileMeta = ["author=Jo Lee"] };
      RawBundle mixedSecond = mixed with { Uploader = "p-4", ContentType = "image/png", FileMeta = ["author=Alex Morgan"] };
      await RawSheets.WriteAsync(client, _index, [full, other, bare, mixed, mixedSecond], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);

      await AssertLeavesAsync(service, new() { ContentTypes = ["application/pdf"] }, other, bare);
      await AssertLeavesAsync(service, new() { ContentTypes = ["image/png"] }, full, bare);
      await AssertLeavesAsync(service, new() { UploadedBy = ["p-4"] }, full, other, bare);
      await AssertLeavesAsync(service, new() { AuthorNames = ["Alex Morgan"] }, other, bare);
      await AssertLeavesAsync(service, new() { AuthorNames = ["Jo Lee"] }, full, other, bare);
      await AssertLeavesAsync(service, new() { DocumentTypeIds = [_type] }, other, bare, mixed);
      await AssertLeavesAsync(service, new() { Untyped = true }, full, mixed);
      await AssertLeavesAsync(service, new() { TagIds = [_tagA] }, other, bare);
      await AssertLeavesAsync(service, new() { TagIds = [_tagA, _tagB] }, bare);
      await AssertLeavesAsync(service, new() { Untagged = true }, full, other, mixed);
      await AssertLeavesAsync(service, new() { StatusIds = [_done] }, other, bare, mixed);
      await AssertLeavesAsync(service, new() { StatusCategories = [StatusCategory.Done], NoStatus = true }, other);
      await AssertLeavesAsync(service, new() { StatusCategories = [StatusCategory.Canceled] }, full, other, bare, mixed);
      await AssertLeavesAsync(service, new() { AssignedToIds = [_me] }, other, bare, mixed);
      await AssertLeavesAsync(service, new() { Unassigned = true }, full);
      await AssertLeavesAsync(service, new() { TagIds = [Guid.NewGuid()] }, full, other, bare, mixed);
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_TagModes_AllNeedsEveryTagAndUntaggedHasNone()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      RawBundle both = Bundle(_tagA, _tagB);
      RawBundle onlyA = Bundle(_tagA);
      RawBundle none = Bundle();
      await RawSheets.WriteAsync(client, _index, [both, onlyA, none], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);

      await AssertFoundAsync(service, new SheetSearchFilters { TagIds = [_tagA, _tagB], TagMode = TagMatchMode.All }, both);
      await AssertFoundAsync(service, new SheetSearchFilters { TagIds = [_tagA, _tagB] }, both, onlyA);
      await AssertFoundAsync(service, new SheetSearchFilters { IncludeUntagged = true, TagMode = TagMatchMode.All }, none);
      await AssertFoundAsync(service, new SheetSearchFilters { TagIds = [_tagB], IncludeUntagged = true }, both, none);
      await AssertFoundAsync(service, new SheetSearchFilters { TagIds = [_tagA], Excluded = new() { TagIds = [_tagB] } }, onlyA);
      await AssertFoundAsync(service, new SheetSearchFilters { TagIds = [_tagA], Excluded = new() { TagIds = [_tagA] } });
    }
  }

  // Every count is the total of the search that picking the option makes, with and without words, and a document of someone
  // else never counts.
  [ContainerFact]
  public async Task GetFacetsAsync_ExcludedValuesAndTagModes_EveryCountEqualsTheTotalItPredicts()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      RawBundle twoFiles = Bundle(_tagA, _tagB) with { DocumentType = _type.ToString(), Pages = 2, Status = _open.ToString() };
      RawBundle full = Bundle(_tagA) with { DocumentType = _type.ToString(), Status = _done.ToString(), AssignedTo = _me.ToString(), FileMeta = ["author=Alex Morgan"] };
      await RawSheets.WriteAsync(client, _index,
        [
          twoFiles,
          twoFiles with { Uploader = "p-2", ContentType = "image/png" },
          full,
          Bundle(_tagB) with { Uploader = "p-2", Pages = 3 },
          Bundle() with { DocumentType = _type.ToString() },
          Bundle() with { ContentType = "image/tiff", FileMeta = ["author=Jo Lee"] },
          full with { Id = Guid.NewGuid(), Token = _token + "-other" },
          Bundle() with { Token = _token + "-other" },
        ], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);
      SheetSearchFilters[] filterSets =
      [
        new() { TagIds = [_tagA], TagMode = TagMatchMode.All },
        new() { TagIds = [_tagA, _tagB], TagMode = TagMatchMode.All },
        new() { TagIds = [_tagA] },
        new() { IncludeUntagged = true, TagMode = TagMatchMode.All },
        new() { TagMode = TagMatchMode.All, Excluded = new() { TagIds = [_tagB] } },
        new() { TagMode = TagMatchMode.All, Excluded = new() { Untagged = true, ContentTypes = ["image/png"] } },
        new() { DocumentTypeIds = [_type], Excluded = new() { UploadedBy = ["p-2"], StatusCategories = [StatusCategory.Done] } },
        new() { Excluded = new() { Untyped = true, AuthorNames = ["Alex Morgan"], AssignedToIds = [_me] } },
      ];

      foreach (string query in new[] { string.Empty, "page", "1 3" })
      {
        foreach (SheetSearchFilters filters in filterSets)
        {
          SheetFacetResult facets = await service.GetFacetsAsync(Request(filters) with { Query = query }, [_token], ct);

          async Task AssertPredictsAsync(FacetCount option, SheetSearchFilters picked) =>
            Assert.Equal(
              (query, option.Value, (await service.SearchSheetsAsync(new SheetSearchRequest(query, 0, 20, picked) { Work = Work }, [_token], ct)).Total),
              (query, option.Value, option.Count));

          foreach (FacetCount tag in facets.Tags)
          {
            // Under All a tag is added to the picked ones; under Any its count is the tag's own, as before.
            Guid id = Guid.Parse(tag.Value ?? string.Empty);
            Guid[] tags = filters.TagMode == TagMatchMode.All ? [.. filters.TagIds, id] : [id];
            await AssertPredictsAsync(tag, filters with { TagIds = tags, IncludeUntagged = false });
          }

          await AssertPredictsAsync(new FacetCount("untagged", facets.Untagged), filters with { TagIds = [], IncludeUntagged = true });
          foreach (FacetCount type in facets.DocumentTypes)
          {
            await AssertPredictsAsync(type, filters with { DocumentTypeIds = type.Value is string id ? [Guid.Parse(id)] : [], IncludeUntyped = type.Value is null });
          }

          foreach (FacetCount fileType in facets.FileTypes)
          {
            await AssertPredictsAsync(fileType, filters with { ContentTypes = [fileType.Value ?? string.Empty] });
          }

          foreach (FacetCount uploader in facets.Uploaders)
          {
            await AssertPredictsAsync(uploader, filters with { UploadedBy = [uploader.Value ?? string.Empty] });
          }

          foreach (FacetCount author in facets.Authors)
          {
            await AssertPredictsAsync(author, filters with { AuthorNames = [author.Value ?? string.Empty] });
          }

          foreach (FacetCount status in facets.Statuses)
          {
            await AssertPredictsAsync(status, filters with { StatusIds = status.Value is string id ? [Guid.Parse(id)] : [], IncludeNoStatus = status.Value is null });
          }

          foreach (FacetCount assignee in facets.Assignees)
          {
            await AssertPredictsAsync(assignee, filters with { AssignedToIds = assignee.Value is string id ? [Guid.Parse(id)] : [], IncludeUnassigned = assignee.Value is null });
          }
        }
      }

      // The numbers themselves, once.
      SheetFacetResult all = await service.GetFacetsAsync(Request(filterSets[0]), [_token], ct);
      SheetFacetResult withoutB = await service.GetFacetsAsync(Request(filterSets[4]), [_token], ct);
      Assert.Equal([new FacetCount(_tagA.ToString(), 2), new FacetCount(_tagB.ToString(), 1)], all.Tags);
      Assert.Equal(2, all.Untagged);
      Assert.Equal([new FacetCount(_tagA.ToString(), 1)], withoutB.Tags);
      Assert.Equal(2, withoutB.Untagged);
    }
  }

  private SheetFacetRequest Request(SheetSearchFilters filters) =>
    new(string.Empty, filters, "UTC", new UploadHistogramSpan(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 30), HistogramInterval.Day), 10, 10, null) { Work = Work };

  private RawBundle Bundle(params Guid[] tags) => new(_token, null, tags.Select(t => t.ToString()).ToList(), "p-1", Noon);

  private Task AssertLeavesAsync(OpenSearchSearchService service, SheetSearchExclusions excluded, params RawBundle[] expected) =>
    AssertFoundAsync(service, new SheetSearchFilters { Excluded = excluded }, expected);

  private async Task AssertFoundAsync(OpenSearchSearchService service, SheetSearchFilters filters, params RawBundle[] expected)
  {
    SheetSearchResult result = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, filters) { Work = Work }, [_token], TestContext.Current.CancellationToken);
    Assert.Equal(expected.Select(b => b.Id).Order(), result.Hits.Select(h => h.BundleId.Value).Order());
    Assert.Equal(expected.Length, result.Total);
  }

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