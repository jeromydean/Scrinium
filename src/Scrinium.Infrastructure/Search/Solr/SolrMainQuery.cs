using System.Globalization;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// The main search query: <see cref="Query"/> goes into <c>q</c> and <see cref="Parameters"/> are sent
/// with it. The text typed in the search box goes to Solr's edismax parser (SEARCH-9), which gives
/// users <c>OR</c>, <c>-word</c>, <c>"phrase"</c>, <c>word*</c> and parentheses. Access, filters and
/// the collapse stay in <c>fq</c>, so nothing typed widens what a user sees.
/// </summary>
/// <param name="Query">The <c>q</c> value.</param>
/// <param name="Parameters">The parameters that go with it, in order; empty for the blank search.</param>
public sealed record SolrMainQuery(string Query, IReadOnlyList<KeyValuePair<string, string>> Parameters)
{
  /// <summary>The query for a blank search box: every document, through the standard parser.</summary>
  public const string MatchAll = "*:*";

  /// <summary>
  /// Builds the main query for the text typed in the search box. A blank text matches every
  /// document. Otherwise the text is sent as typed with <c>defType=edismax</c> over
  /// <see cref="SolrSearchService.SearchFields"/>; when the whole text is one whole number from 1 to
  /// <see cref="long.MaxValue"/>, <c>doc_number</c> is searched too.
  /// </summary>
  /// <param name="userQuery">The text typed in the search box.</param>
  public static SolrMainQuery Build(string? userQuery)
  {
    if (string.IsNullOrWhiteSpace(userQuery))
    {
      return new SolrMainQuery(MatchAll, []);
    }

    List<string> fields = [.. SolrSearchService.SearchFields];
    if (IsDocumentNumber(userQuery))
    {
      fields.Add(SolrQuery.DocNumberField);
    }

    return new SolrMainQuery(
      userQuery,
      [
        new("defType", "edismax"),
        new("qf", string.Join(' ', fields)),
        // No field syntax and no embedded queries (_query_) until fields are allowlisted on purpose.
        new("uf", "-*"),
        // Every word is required unless the user writes OR.
        new("q.op", "AND"),
        // Only uppercase OR, AND and NOT are operators, so "or" stays a word people can search for.
        new("lowercaseOperators", "false"),
        // A word found in several fields scores a little higher than in one.
        new("tie", "0.1"),
      ]);
  }

  // Only digits: no sign, no spaces inside, no decimal point; long.MaxValue at most.
  private static bool IsDocumentNumber(string userQuery) =>
    long.TryParse(userQuery.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long number) && number >= 1;
}