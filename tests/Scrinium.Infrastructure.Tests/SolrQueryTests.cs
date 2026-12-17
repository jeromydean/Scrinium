using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SolrQueryTests
{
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
  public void BuildRootAccessFilter_Tokens_JoinsRootsWithTheTokensToEverySheetsRootId()
  {
    string? filter = SolrQuery.BuildRootAccessFilter(["user_1", "role_admin"]);

    Assert.Equal("{!join from=id to=root_id}allowed_access_tokens:(\"user_1\" OR \"role_admin\")", filter);
  }

  [Fact]
  public void BuildRootAccessFilter_InjectionAttempt_StaysInsideQuotedPhrase()
  {
    string? filter = SolrQuery.BuildRootAccessFilter(["x\"} *:* {\""]);

    Assert.Equal("{!join from=id to=root_id}allowed_access_tokens:(\"x\\\"} *:* {\\\"\")", filter);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" , ")]
  public void BuildRootAccessFilter_NoUsableTokens_ReturnsNull(string commaSeparatedTokens)
  {
    string[] tokens = commaSeparatedTokens.Length == 0 ? [] : commaSeparatedTokens.Split(',');

    Assert.Null(SolrQuery.BuildRootAccessFilter(tokens));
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
}