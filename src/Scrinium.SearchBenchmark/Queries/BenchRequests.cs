using System.Globalization;
using System.Text.Json;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.SearchBenchmark.Queries;

/// <summary>
/// Builds search requests in the production shape (<see cref="SolrSearchService"/>): the sheet filter,
/// the ACL filter, the collapse to one hit per bundle, the same query fields, sort and field list, 50 rows,
/// and no highlighting.
/// </summary>
public static class BenchRequests
{
  /// <summary>Rows a page, as the API asks for.</summary>
  public const int PageRows = 50;

  private const string SheetFilter = SolrQuery.DocTypeField + ":" + SolrSheetDocument.SheetDocType;

  private const string CollapseFilter = "{!collapse tag=" + SolrSearchService.BundleTag + " field=" + SolrQuery.BundleIdField
    + " sort='score desc," + SolrQuery.PositionField + " asc'}";

  private const string Sort = "score desc," + SolrQuery.BundleIdField + " asc";

  private static readonly string FieldList = string.Join(
    ",",
    SolrQuery.IdField,
    SolrQuery.SheetIdField,
    SolrQuery.BundleIdField,
    SolrQuery.PositionField,
    SolrQuery.DocNumberField,
    SolrQuery.FileNameField,
    SolrQuery.ContentTypeField,
    SolrQuery.UploadedAtField);

  /// <summary>The planned facet: extensions counted by distinct bundle over every matching sheet (collapse excluded).</summary>
  public static string FacetJson { get; } = JsonSerializer.Serialize(new Dictionary<string, object>
  {
    ["ext"] = new Dictionary<string, object>
    {
      ["type"] = "terms",
      ["field"] = SolrQuery.FileExtField,
      ["domain"] = new Dictionary<string, object> { ["excludeTags"] = SolrSearchService.BundleTag },
      ["facet"] = new Dictionary<string, object> { ["bundles"] = "unique(" + SolrQuery.BundleIdField + ")" },
    },
  });

  /// <summary>Builds the relative <c>select</c> URL for one request.</summary>
  /// <param name="kind">The query kind; <see cref="QueryKind.Facet"/> adds <see cref="FacetJson"/>.</param>
  /// <param name="userQuery">The words typed, blank for the empty search.</param>
  /// <param name="filter">The ACL filter.</param>
  /// <param name="rows">Rows to return.</param>
  /// <exception cref="ArgumentNullException"><paramref name="filter"/> is null.</exception>
  public static string SelectUrl(QueryKind kind, string? userQuery, AclFilter filter, int rows = PageRows)
  {
    ArgumentNullException.ThrowIfNull(filter);
    ArgumentOutOfRangeException.ThrowIfNegative(rows);

    List<KeyValuePair<string, string>> extra = [.. filter.Parameters];
    if (kind == QueryKind.Facet)
    {
      extra.Add(new("json.facet", FacetJson));
    }

    return SolrQuery.BuildSelectUrl(
      SolrQuery.BuildFieldsQueryWithNumber(SolrSearchService.SearchFields, SolrQuery.DocNumberField, userQuery),
      [SheetFilter, filter.Filter, CollapseFilter],
      0,
      rows,
      Sort,
      FieldList,
      extra);
  }

  /// <summary>Formats a number for a URL parameter.</summary>
  public static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}