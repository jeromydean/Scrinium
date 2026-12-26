using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Containers.Tests;

// WORK-1 on a real node: the status, assignee and date filters, their facets, the date sorts and which filters are in use.
// Each test writes its own bundles under its own token.
public sealed class OpenSearchWorkTests
{
  private static readonly DateTimeOffset Noon = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
  private static readonly DateOnly Today = new(2026, 12, 26);

  private readonly OpenSearchFixture _openSearch;
  private readonly string _token = "user_work-" + Guid.NewGuid().ToString("N")[..12];
  private readonly Guid _open = Guid.NewGuid();
  private readonly Guid _done = Guid.NewGuid();
  private readonly Guid _me = Guid.NewGuid();
  private readonly Guid _group = Guid.NewGuid();
  private string _index = string.Empty;

  public OpenSearchWorkTests(OpenSearchFixture openSearch)
  {
    _openSearch = openSearch;
  }

  private SearchWorkContext Work => new(Today, new Dictionary<Guid, StatusCategory> { [_open] = StatusCategory.New, [_done] = StatusCategory.Done });

  [ContainerFact]
  public async Task SearchSheetsAsync_WorkFilters_FindTheirDocuments()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      RawBundle overdue = Bundle() with { Status = _open.ToString(), AssignedTo = _me.ToString(), DueDate = Today.AddDays(-1) };
      RawBundle paidLate = Bundle() with { Status = _done.ToString(), AssignedTo = _group.ToString(), DueDate = Today.AddDays(-5), ExpiresDate = Today.AddDays(-1) };
      RawBundle dueToday = Bundle() with { DueDate = Today, DocumentDate = new DateOnly(2026, 11, 30) };
      RawBundle bare = Bundle();
      await RawSheets.WriteAsync(client, _index, [overdue, paidLate, dueToday, bare], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);

      await AssertFoundAsync(service, new SheetSearchFilters { StatusIds = [_open] }, overdue);
      await AssertFoundAsync(service, new SheetSearchFilters { StatusCategories = [StatusCategory.Done] }, paidLate);
      await AssertFoundAsync(service, new SheetSearchFilters { StatusCategories = [StatusCategory.InProgress] });
      await AssertFoundAsync(service, new SheetSearchFilters { IncludeNoStatus = true }, dueToday, bare);
      await AssertFoundAsync(service, new SheetSearchFilters { AssignedToIds = [_me], IncludeUnassigned = true }, overdue, dueToday, bare);
      await AssertFoundAsync(service, new SheetSearchFilters { Due = new DayFilter(DayChoice.Overdue) }, overdue);
      await AssertFoundAsync(service, new SheetSearchFilters { Due = new DayFilter(DayChoice.Next7Days) }, dueToday);
      await AssertFoundAsync(service, new SheetSearchFilters { Due = new DayFilter(null, null, Today.AddDays(-1)) }, overdue, paidLate);
      await AssertFoundAsync(service, new SheetSearchFilters { Due = new DayFilter(DayChoice.None) }, bare);
      await AssertFoundAsync(service, new SheetSearchFilters { Expires = new DayFilter(DayChoice.Expired) }, paidLate);
      await AssertFoundAsync(service, new SheetSearchFilters { DocumentDate = new DayFilter(DayChoice.LastMonth) }, dueToday);
    }
  }

  // Dates are plain days: a caller far from UTC finds the same ones.
  [ContainerFact]
  public async Task SearchSheetsAsync_DateRangeInAnotherTimeZone_DoesNotShiftTheDay()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      RawBundle due = Bundle() with { DueDate = Today };
      await RawSheets.WriteAsync(client, _index, [due, Bundle() with { DueDate = Today.AddDays(1) }, Bundle() with { DueDate = Today.AddDays(-1) }], ct);
      SheetSearchRequest request = new(string.Empty, 0, 20, new SheetSearchFilters { Due = new DayFilter(null, Today, Today) }) { TimeZoneId = "Pacific/Auckland", Work = Work };

      SheetSearchResult result = await TestSearchService.Create(client, _index).SearchSheetsAsync(request, [_token], ct);

      SheetSearchHit hit = Assert.Single(result.Hits);
      Assert.Equal((due.Id, (DateOnly?)Today), (hit.BundleId.Value, hit.DueDate));
    }
  }

  [ContainerFact]
  public async Task SearchSheetsAsync_DueSort_PutsDocumentsWithoutADateLastBothWays()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      RawBundle early = Bundle() with { DueDate = Today };
      RawBundle late = Bundle() with { DueDate = Today.AddDays(9) };
      RawBundle none = Bundle();
      await RawSheets.WriteAsync(client, _index, [none, late, early], ct);
      OpenSearchSearchService service = TestSearchService.Create(client, _index);

      SheetSearchResult ascending = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, SheetSearchFilters.None, SearchSort.DueAscending), [_token], ct);
      SheetSearchResult descending = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, SheetSearchFilters.None, SearchSort.DueDescending), [_token], ct);

      Assert.Equal([early.Id, late.Id, none.Id], ascending.Hits.Select(h => h.BundleId.Value));
      Assert.Equal([late.Id, early.Id, none.Id], descending.Hits.Select(h => h.BundleId.Value));
    }
  }

  [ContainerFact]
  public async Task GetFacetsAsync_WorkFacets_CountDocumentsAndKeepTheirOwnOtherOptions()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [
          Bundle(pages: 3) with { Status = _open.ToString(), AssignedTo = _me.ToString(), DueDate = Today.AddDays(-1) },
          Bundle() with { Status = _done.ToString(), AssignedTo = _group.ToString(), DueDate = Today.AddDays(-1) },
          Bundle() with { DueDate = Today },
        ], ct);
      SheetFacetRequest request = new(string.Empty, new SheetSearchFilters { StatusIds = [_open] }, "UTC",
        new UploadHistogramSpan(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 30), HistogramInterval.Day), 10, 10, _me.ToString())
      {
        Work = Work,
      };
      OpenSearchSearchService service = TestSearchService.Create(client, _index);

      SheetFacetResult open = await service.GetFacetsAsync(request, [_token], ct);
      SheetFacetResult all = await service.GetFacetsAsync(request with { Filters = SheetSearchFilters.None }, [_token], ct);

      Assert.Contains(new FacetCount(_open.ToString(), 1), open.Statuses);
      Assert.Contains(new FacetCount(_done.ToString(), 1), open.Statuses);
      Assert.Equal(new FacetCount(null, 1), open.Statuses[^1]);
      Assert.Equal([new FacetCount(_me.ToString(), 1), new FacetCount(null, 0)], open.Assignees);
      Assert.Contains(new FacetCount("overdue", 1), all.DueDates);
      Assert.Contains(new FacetCount("next7", 1), all.DueDates);
      Assert.Contains(new FacetCount("none", 3), all.ExpiresDates);
    }
  }

  [ContainerFact]
  public async Task GetUsedFiltersAsync_Documents_AnswersOnlyFromThoseTheCallerSees()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    using (HttpClient client = await ClientAsync(ct))
    {
      await RawSheets.WriteAsync(client, _index,
        [Bundle() with { DueDate = Today }, Bundle() with { Token = _token + "-other", Status = _open.ToString(), AssignedTo = _me.ToString() }], ct);

      UsedFilters used = await TestSearchService.Create(client, _index).GetUsedFiltersAsync([_token], ct);

      Assert.Equal(new UsedFilters(false, false, false, true, false), used);
    }
  }

  private RawBundle Bundle(int pages = 1) => new(_token, null, [], "p-1", Noon, pages);

  private async Task AssertFoundAsync(OpenSearchSearchService service, SheetSearchFilters filters, params RawBundle[] expected)
  {
    SheetSearchResult result = await service.SearchSheetsAsync(new SheetSearchRequest(string.Empty, 0, 20, filters) { Work = Work }, [_token], TestContext.Current.CancellationToken);
    Assert.Equal(expected.Select(b => b.Id).Order(), result.Hits.Select(h => h.BundleId.Value).Order());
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