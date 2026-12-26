using System.Text.Json.Nodes;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

// WORK-1: the status, assignee and date filters and their facets.
public sealed class OpenSearchWorkFiltersTests
{
  private const string New1 = "0193f000-0000-7000-8000-000000000001";
  private const string Done1 = "0193f000-0000-7000-8000-000000000002";
  private const string Canceled1 = "0193f000-0000-7000-8000-000000000003";
  private static readonly string[] Tokens = ["user_1"];

  private static readonly SearchWorkContext Work = new(new DateOnly(2026, 12, 26), new Dictionary<Guid, StatusCategory>
  {
    [Guid.Parse(New1)] = StatusCategory.New,
    [Guid.Parse(Done1)] = StatusCategory.Done,
    [Guid.Parse(Canceled1)] = StatusCategory.Canceled,
  });

  [Fact]
  public void Filters_CategoryAndStatus_AreAlternativesInOneClause()
  {
    string clause = Clause(new SheetSearchFilters { StatusIds = [Guid.Parse(New1)], StatusCategories = [StatusCategory.Done] });

    Assert.Equal("{\"terms\":{\"status\":[\"" + New1 + "\",\"" + Done1 + "\"]}}", clause);
  }

  [Fact]
  public void Filters_CategoryWithoutStatuses_MatchesNothing()
  {
    Assert.Equal("""{"terms":{"status":[]}}""", Clause(new SheetSearchFilters { StatusCategories = [StatusCategory.InProgress] }));
  }

  [Fact]
  public void Filters_NoStatusAndUnassigned_AreMissingFields()
  {
    Assert.Equal("""{"bool":{"must_not":[{"exists":{"field":"status"}}]}}""", Clause(new SheetSearchFilters { IncludeNoStatus = true }));
    Assert.Equal("""{"bool":{"must_not":[{"exists":{"field":"assigned_to"}}]}}""", Clause(new SheetSearchFilters { IncludeUnassigned = true }));
  }

  [Fact]
  public void Filters_AssigneeOrNobody_IsEither()
  {
    string clause = Clause(new SheetSearchFilters { AssignedToIds = [Guid.Parse(New1)], IncludeUnassigned = true });

    Assert.Equal("{\"bool\":{\"should\":[{\"terms\":{\"assigned_to\":[\"" + New1 + "\"]}},{\"bool\":{\"must_not\":[{\"exists\":{\"field\":\"assigned_to\"}}]}}],\"minimum_should_match\":1}}", clause);
  }

  [Theory]
  [InlineData(DayChoice.Overdue)]
  [InlineData(DayChoice.Today)]
  [InlineData(DayChoice.Next7Days)]
  [InlineData(DayChoice.Next30Days)]
  public void Filters_NamedDueChoice_LeavesOutClosedDocuments(DayChoice choice)
  {
    string clause = Clause(new SheetSearchFilters { Due = new DayFilter(choice) });

    Assert.Contains("\"must_not\":[{\"terms\":{\"status\":[\"" + Done1 + "\",\"" + Canceled1 + "\"]}}]", clause, StringComparison.Ordinal);
  }

  [Fact]
  public void Filters_DueRangeNoDueDateAndExpired_KeepClosedDocuments()
  {
    Assert.DoesNotContain("status", Clause(new SheetSearchFilters { Due = new DayFilter(null, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)) }), StringComparison.Ordinal);
    Assert.DoesNotContain("status", Clause(new SheetSearchFilters { Due = new DayFilter(DayChoice.None) }), StringComparison.Ordinal);
    Assert.DoesNotContain("status", Clause(new SheetSearchFilters { Expires = new DayFilter(DayChoice.Expired) }), StringComparison.Ordinal);
  }

  [Fact]
  public void BuildFilters_NamedChoiceWithoutAContext_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => OpenSearchSearchService.BuildFilters(new SheetSearchFilters { Due = new DayFilter(DayChoice.Today) }, "UTC", null));
  }

  [Fact]
  public void BuildFacets_EachNewFacet_LeavesOutItsOwnFilterAndKeepsTheOthers()
  {
    SheetSearchFilters filters = new()
    {
      StatusIds = [Guid.Parse(New1)],
      AssignedToIds = [Guid.Parse(Canceled1)],
      DocumentDate = new DayFilter(DayChoice.ThisYear),
      Due = new DayFilter(null, new DateOnly(2026, 12, 1), null),
      Expires = new DayFilter(DayChoice.Next90Days),
    };
    Dictionary<string, string> own = new()
    {
      [OpenSearchFacetsQuery.StatusesAggregation] = "\"status\"",
      [OpenSearchFacetsQuery.AssigneesAggregation] = "\"assigned_to\"",
      [OpenSearchFacetsQuery.DocumentDatesAggregation] = "\"document_date\"",
      [OpenSearchFacetsQuery.DueDatesAggregation] = "\"due_date\"",
      [OpenSearchFacetsQuery.ExpiresDatesAggregation] = "\"expires_date\"",
    };

    JsonNode aggregations = Facets(filters)["aggs"] ?? throw new InvalidOperationException("No facets.");

    foreach ((string facet, string field) in own)
    {
      string filter = aggregations[facet]?["filter"]?.ToJsonString() ?? string.Empty;
      Assert.DoesNotContain(field, filter, StringComparison.Ordinal);
      Assert.All(own.Values.Where(f => f != field), f => Assert.Contains(f, filter, StringComparison.Ordinal));
    }
  }

  [Fact]
  public void BuildFacets_Assignees_AskForTheSelectedTheCallersGroupsAndTheCaller()
  {
    JsonNode? selected = Facets(new SheetSearchFilters { AssignedToIds = [Guid.Parse(New1)] })["aggs"]?[OpenSearchFacetsQuery.AssigneesAggregation]?["aggs"]?["selected"];

    Assert.Equal("[\"" + New1 + "\",\"" + Done1 + "\",\"me\"]", selected?["terms"]?["include"]?.ToJsonString());
  }

  [Fact]
  public void ParseFacets_NewFacets_AreReadWithNoneLast()
  {
    const string json = """
      {"took":1,"aggregations":{
        "statuses":{"values":{"buckets":[{"key":"s1","doc_count":3}]},"none":{"doc_count":2}},
        "assignees":{"top":{"buckets":[{"key":"a","doc_count":4}]},"selected":{"buckets":[{"key":"a","doc_count":4},{"key":"b","doc_count":1}]},"none":{"doc_count":7}},
        "due_dates":{"values":{"buckets":{"overdue":{"doc_count":5},"today":{"doc_count":0}}}}}}
      """;

    SheetFacetResult result = OpenSearchFacetsQuery.Parse(json, HistogramInterval.Day);

    Assert.Equal([new FacetCount("s1", 3), new FacetCount(null, 2)], result.Statuses);
    Assert.Equal([new FacetCount("a", 4), new FacetCount("b", 1), new FacetCount(null, 7)], result.Assignees);
    Assert.Equal([new FacetCount("overdue", 5), new FacetCount("today", 0)], result.DueDates);
    Assert.Empty(result.ExpiresDates);
  }

  [Fact]
  public void UsedFilters_NoTokens_BuildsNothingAndAnswersReadWhichFieldsHaveDocuments()
  {
    Assert.Null(OpenSearchUsedFiltersQuery.Build([]));
    UsedFilters used = OpenSearchUsedFiltersQuery.Parse("""{"aggregations":{"status":{"doc_count":2},"assigned_to":{"doc_count":0},"due_date":{"doc_count":1}}}""");

    Assert.Equal(new UsedFilters(true, false, false, true, false), used);
  }

  private static string Clause(SheetSearchFilters filters) => Assert.Single(OpenSearchSearchService.BuildFilters(filters, "UTC", Work)).ToJsonString();

  private static JsonObject Facets(SheetSearchFilters filters)
  {
    SheetFacetRequest request = new(string.Empty, filters, "UTC", new UploadHistogramSpan(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 30), HistogramInterval.Day), 10, 10, "me")
    {
      CallerGroupIds = [Guid.Parse(Done1)],
      Work = Work,
    };
    return OpenSearchFacetsQuery.Build(request, Tokens) ?? throw new InvalidOperationException("No body.");
  }
}