using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrQueryTests
{
  private static readonly string[] TwoFields = ["name", "page_text"];

  [Theory]
  [InlineData("plain", "plain")]
  [InlineData("a:b", "a\\:b")]
  [InlineData("x) OR *:*", "x\\)\\ OR\\ \\*\\:\\*")]
  [InlineData("\"quoted\\\"", "\\\"quoted\\\\\\\"")]
  [InlineData("", "")]
  public void EscapeTerm_SpecialCharacters_AreEscaped(string input, string expected)
  {
    Assert.Equal(expected, SolrQuery.EscapeTerm(input));
  }

  [Fact]
  public void Quote_ValueWithQuotesAndBackslashes_IsEscapedInsideQuotes()
  {
    Assert.Equal("\"a\\\"b\\\\c\"", SolrQuery.Quote("a\"b\\c"));
  }

  [Theory]
  [InlineData(null, "*:*")]
  [InlineData("   ", "*:*")]
  [InlineData("invoice", "name:(invoice)")]
  [InlineData("acme  invoice", "name:(acme AND invoice)")]
  [InlineData("*:*", "name:(\\*\\:\\*)")]
  public void BuildFieldQuery_UserQuery_BuildsEscapedConjunction(string? userQuery, string expected)
  {
    Assert.Equal(expected, SolrQuery.BuildFieldQuery("name", userQuery));
  }

  [Theory]
  [InlineData("invoice", "name:(invoice) OR page_text:(invoice)")]
  [InlineData("acme  invoice", "name:(acme AND invoice) OR page_text:(acme AND invoice)")]
  [InlineData("x) *:*", "name:(x\\) AND \\*\\:\\*) OR page_text:(x\\) AND \\*\\:\\*)")]
  public void BuildFieldsQuery_UserQuery_JoinsEscapedConjunctionPerFieldWithOr(string userQuery, string expected)
  {
    Assert.Equal(expected, SolrQuery.BuildFieldsQuery(TwoFields, userQuery));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData(" \t ")]
  public void BuildFieldsQuery_BlankQuery_MatchesAll(string? userQuery)
  {
    Assert.Equal("*:*", SolrQuery.BuildFieldsQuery(TwoFields, userQuery));
  }

  [Fact]
  public void BuildFieldsQuery_NoFields_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => SolrQuery.BuildFieldsQuery([], "invoice"));
  }

  [Fact]
  public void BuildFieldsQuery_BlankField_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => SolrQuery.BuildFieldsQuery(["name", " "], "invoice"));
  }

  [Fact]
  public void BuildFieldsQuery_NullFields_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SolrQuery.BuildFieldsQuery(null!, "invoice")); // null! tests the guard.
  }

  [Fact]
  public void BuildAccessFilter_Tokens_QuotesAndDeduplicates()
  {
    string? filter = SolrQuery.BuildAccessFilter(["user_1", "role_admin", "user_1", " "]);

    Assert.Equal("allowed_access_tokens:(\"user_1\" OR \"role_admin\")", filter);
  }

  [Fact]
  public void BuildAccessFilter_InjectionAttempt_StaysInsideQuotedPhrase()
  {
    string? filter = SolrQuery.BuildAccessFilter(["x\") OR *:* OR (\""]);

    Assert.Equal("allowed_access_tokens:(\"x\\\") OR *:* OR (\\\"\")", filter);
  }

  [Fact]
  public void BuildAccessFilter_NullTokens_ReturnsNull()
  {
    Assert.Null(SolrQuery.BuildAccessFilter(null));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" , ")]
  public void BuildAccessFilter_NoUsableTokens_ReturnsNull(string commaSeparatedTokens)
  {
    string[] tokens = commaSeparatedTokens.Length == 0 ? [] : commaSeparatedTokens.Split(',');

    Assert.Null(SolrQuery.BuildAccessFilter(tokens));
  }

  [Fact]
  public void BuildBundleAccessFilter_Tokens_JoinsBundleDocumentsWithTheTokensOnBundleId()
  {
    string? filter = SolrQuery.BuildBundleAccessFilter(["user_1", "role_admin"]);

    Assert.Equal("{!join from=bundle_id to=bundle_id}allowed_access_tokens:(\"user_1\" OR \"role_admin\")", filter);
  }

  [Fact]
  public void BuildBundleAccessFilter_InjectionAttempt_StaysInsideQuotedPhrase()
  {
    string? filter = SolrQuery.BuildBundleAccessFilter(["x\"} *:* {\""]);

    Assert.Equal("{!join from=bundle_id to=bundle_id}allowed_access_tokens:(\"x\\\"} *:* {\\\"\")", filter);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" , ")]
  public void BuildBundleAccessFilter_NoUsableTokens_ReturnsNull(string commaSeparatedTokens)
  {
    string[] tokens = commaSeparatedTokens.Length == 0 ? [] : commaSeparatedTokens.Split(',');

    Assert.Null(SolrQuery.BuildBundleAccessFilter(tokens));
  }

  [Fact]
  public void BuildSelectUrl_QueryAndFilters_AreUrlEncodedAndRelative()
  {
    string url = SolrQuery.BuildSelectUrl("name:(a&b)", ["doc_type:bundle", "x y"]);

    Assert.Equal("select?wt=json&q=name%3A%28a%26b%29&fq=doc_type%3Abundle&fq=x%20y", url);
  }

  [Fact]
  public void BuildSelectUrl_PagingSortAndFieldList_AreAppendedUrlEncoded()
  {
    string url = SolrQuery.BuildSelectUrl("*:*", ["doc_type:sheet"], start: 40, rows: 10, sort: "score desc,id asc", fieldList: "id,name");

    Assert.Equal("select?wt=json&q=%2A%3A%2A&fq=doc_type%3Asheet&start=40&rows=10&sort=score%20desc%2Cid%20asc&fl=id%2Cname", url);
  }

  [Fact]
  public void BuildIdQuery_Ids_QuotesEachDistinctIdInADisjunction()
  {
    Assert.Equal("id:(\"a\" OR \"b\\\"c\")", SolrQuery.BuildIdQuery(["a", "b\"c", "a"]));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" , ")]
  public void BuildIdQuery_NoUsableIds_ReturnsNull(string commaSeparatedIds)
  {
    string[] ids = commaSeparatedIds.Length == 0 ? [] : commaSeparatedIds.Split(',');

    Assert.Null(SolrQuery.BuildIdQuery(ids));
  }
  [Fact]
  public void BuildBundleJoinFilter_Values_JoinsBundleDocumentsWithTheQuotedValuesOnBundleId()
  {
    string? filter = SolrQuery.BuildBundleJoinFilter("tags", ["needs-review", "x\"} *:* {\"", "needs-review"]);

    Assert.Equal("{!join from=bundle_id to=bundle_id}tags:(\"needs-review\" OR \"x\\\"} *:* {\\\"\")", filter);
  }

  [Fact]
  public void BuildBundleJoinFilter_NoUsableValues_ReturnsNull()
  {
    Assert.Null(SolrQuery.BuildBundleJoinFilter("tags", [" ", ""]));
  }

  [Fact]
  public void BuildBundleAccessFilter_Tokens_EqualsTheGenericJoinOverTheTokenField()
  {
    string[] tokens = ["user_1", "role_admin"];

    Assert.Equal(SolrQuery.BuildBundleJoinFilter("allowed_access_tokens", tokens), SolrQuery.BuildBundleAccessFilter(tokens));
  }

  [Fact]
  public void BuildPairFilter_Pairs_QuotesEachEncodedPairInADisjunction()
  {
    string? filter = SolrQuery.BuildPairFilter("file_meta", [new MetadataEntry("dept", "a=b"), new MetadataEntry("note", "say \"hi\" \\"), new MetadataEntry("dept", "a=b")]);

    Assert.Equal("file_meta:(\"dept=a=b\" OR \"note=say \\\"hi\\\" \\\\\")", filter);
  }

  [Fact]
  public void BuildPairFilter_NoPairs_ReturnsNull()
  {
    Assert.Null(SolrQuery.BuildPairFilter("file_meta", []));
  }

  [Fact]
  public void BuildPairFilter_InvalidKey_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => SolrQuery.BuildPairFilter("file_meta", [new MetadataEntry("Bad Key", "v")]));
  }

  [Fact]
  public void BuildAnyOfFilter_Values_QuotesDistinctNonBlankValues()
  {
    Assert.Equal("content_type:(\"application/pdf\" OR \"image/png\")", SolrQuery.BuildAnyOfFilter("content_type", ["application/pdf", " ", "image/png", "application/pdf"]));
  }

  [Fact]
  public void BuildNumberFilter_Numbers_JoinsDistinctNumbers()
  {
    Assert.Equal("doc_number:(1 OR 9223372036854775807)", SolrQuery.BuildNumberFilter("doc_number", [1, long.MaxValue, 1]));
    Assert.Null(SolrQuery.BuildNumberFilter("doc_number", []));
  }

  [Theory]
  [InlineData("2024-01-01", "2024-01-31", "f:[2024-01-01T00:00:00Z TO 2024-01-31T00:00:00Z+1DAY}")]
  [InlineData("2024-01-01", null, "f:[2024-01-01T00:00:00Z TO *]")]
  [InlineData(null, "2024-01-31", "f:[* TO 2024-01-31T00:00:00Z+1DAY}")]
  [InlineData("2026-01-01", "2026-01-01", "f:[2026-01-01T00:00:00Z TO 2026-01-01T00:00:00Z+1DAY}")]
  public void BuildDayRangeFilter_OneOrBothSides_CoversWholeUtcDays(string? from, string? to, string expected)
  {
    DateOnly? fromDay = from is null ? null : DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture);
    DateOnly? toDay = to is null ? null : DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture);

    Assert.Equal(expected, SolrQuery.BuildDayRangeFilter("f", fromDay, toDay));
  }

  [Fact]
  public void BuildDayRangeFilter_NeitherSide_ReturnsNull()
  {
    Assert.Null(SolrQuery.BuildDayRangeFilter("f", null, null));
  }

  [Fact]
  public void Tag_Filter_PrefixesTheTagLocalParameter()
  {
    Assert.Equal("{!tag=contentType}content_type:(\"a\")", SolrQuery.Tag("contentType", "content_type:(\"a\")"));
  }

  [Theory]
  [InlineData("bad tag")]
  [InlineData("x}y")]
  [InlineData("")]
  public void Tag_TagWithOtherCharacters_ThrowsArgumentException(string tag)
  {
    Assert.Throws<ArgumentException>(() => SolrQuery.Tag(tag, "f:x"));
  }

  [Theory]
  [InlineData("10423", "name:(10423) OR page_text:(10423) OR doc_number:10423")]
  [InlineData(" 1 ", "name:(1) OR page_text:(1) OR doc_number:1")]
  [InlineData("9223372036854775807", "name:(9223372036854775807) OR page_text:(9223372036854775807) OR doc_number:9223372036854775807")]
  public void BuildFieldsQueryWithNumber_WholeNumberQuery_AddsTheNumberClause(string userQuery, string expected)
  {
    Assert.Equal(expected, SolrQuery.BuildFieldsQueryWithNumber(TwoFields, "doc_number", userQuery));
  }

  [Theory]
  [InlineData("0")]
  [InlineData("-5")]
  [InlineData("1.5")]
  [InlineData("10423 invoice")]
  [InlineData("9223372036854775808")]
  [InlineData("abc")]
  public void BuildFieldsQueryWithNumber_OtherQuery_AddsNoNumberClause(string userQuery)
  {
    Assert.DoesNotContain("doc_number", SolrQuery.BuildFieldsQueryWithNumber(TwoFields, "doc_number", userQuery), StringComparison.Ordinal);
  }

  [Fact]
  public void BuildFieldsQueryWithNumber_BlankQuery_MatchesAll()
  {
    Assert.Equal("*:*", SolrQuery.BuildFieldsQueryWithNumber(TwoFields, "doc_number", " "));
  }

  [Fact]
  public void BuildSelectUrl_ExtraParameters_AreAppendedInOrderUrlEncoded()
  {
    string url = SolrQuery.BuildSelectUrl("*:*", [], extraParameters: [new("hl.fl", "page_text"), new("hl.tag.pre", "\uE000&")]);

    Assert.Equal("select?wt=json&q=%2A%3A%2A&hl.fl=page_text&hl.tag.pre=%EE%80%80%26", url);
  }
}