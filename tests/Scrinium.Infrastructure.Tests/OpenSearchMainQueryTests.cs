using System.Text.Json.Nodes;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public class OpenSearchMainQueryTests
{
  [Theory]
  [InlineData("invoice OR receipt", "invoice | receipt")]
  [InlineData("invoice AND receipt", "invoice + receipt")]
  [InlineData("acme NOT draft", "acme -draft")]
  [InlineData("acme NOT (draft OR copy)", "acme -(draft | copy)")]
  [InlineData("acme (invoice OR receipt)", "acme (invoice | receipt)")]
  [InlineData("acme -draft", "acme -draft")]
  [InlineData("inv*", "inv*")]
  [InlineData("black or white and not grey", "black or white and not grey")]
  [InlineData("\"cats AND dogs\" OR birds", "\"cats AND dogs\" | birds")]
  [InlineData("\"unclosed OR phrase", "\"unclosed OR phrase")]
  [InlineData("  spaced   out\twords ", "spaced out words")]
  [InlineData("acme NOT", "acme")]
  [InlineData("ORegon ANDes NOTe", "ORegon ANDes NOTe")]
  [InlineData("", "")]
  public void Rewrite_Text_ReplacesUppercaseOperatorWordsOutsideQuotes(string userQuery, string expected)
  {
    Assert.Equal(expected, OpenSearchMainQuery.Rewrite(userQuery));
  }

  [Fact]
  public void Rewrite_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => OpenSearchMainQuery.Rewrite(null!)); // Null is the case under test.
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void Build_BlankText_MatchesAll(string? userQuery)
  {
    JsonObject query = OpenSearchMainQuery.Build(userQuery);

    Assert.Equal("""{"match_all":{}}""", query.ToJsonString());
  }

  [Fact]
  public void Build_Text_IsASimpleQueryStringOverTheSearchFieldsWithAndAsDefault()
  {
    JsonNode? simple = OpenSearchMainQuery.Build("acme OR beta")["simple_query_string"];

    Assert.NotNull(simple);
    Assert.Equal("acme | beta", simple["query"]?.GetValue<string>());
    Assert.Equal(OpenSearchMainQuery.SearchFields, simple["fields"]!.AsArray().Select(f => f!.GetValue<string>())); // Set by Build.
    Assert.Equal("and", simple["default_operator"]?.GetValue<string>());
    Assert.Equal(OpenSearchMainQuery.Flags, simple["flags"]?.GetValue<string>());
    Assert.True(simple["lenient"]?.GetValue<bool>());
  }

  [Fact]
  public void Build_BundleText_SearchesItInPlaceOfThePageTextAndKeepsTheOtherFields()
  {
    JsonNode? fields = OpenSearchMainQuery.Build("acme", OpenSearchFields.BundleTextField)["simple_query_string"]?["fields"];

    Assert.Equal(
      OpenSearchMainQuery.SearchFields.Select(f => f == OpenSearchFields.PageTextField ? OpenSearchFields.BundleTextField : f),
      fields?.AsArray().Select(f => f?.GetValue<string>()));
  }

  [Fact]
  public void SearchFields_Title_ComesFirstBoostedAbovePageText()
  {
    Assert.Equal("title^3", OpenSearchMainQuery.SearchFields[0]);
    Assert.Contains(OpenSearchFields.PageTextField, OpenSearchMainQuery.SearchFields);
  }

  [Fact]
  public void BuildTitleBonus_Query_AddsAFixedScoreWhenTheTitleMatchesTheRewrittenQuery()
  {
    JsonObject? bonus = OpenSearchMainQuery.BuildTitleBonus("lease NOT draft");

    Assert.NotNull(bonus);
    JsonNode? constant = bonus["constant_score"];
    Assert.Equal(OpenSearchMainQuery.TitleMatchBonus, constant?["boost"]?.GetValue<int>());
    JsonNode? simple = constant?["filter"]?["simple_query_string"];
    Assert.Equal("lease -draft", simple?["query"]?.GetValue<string>());
    Assert.Equal("""["title"]""", simple?["fields"]?.ToJsonString());
    Assert.Equal(("and", OpenSearchMainQuery.Flags), (simple?["default_operator"]?.GetValue<string>(), simple?["flags"]?.GetValue<string>()));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  public void BuildTitleBonus_NoQuery_ReturnsNull(string? userQuery)
  {
    Assert.Null(OpenSearchMainQuery.BuildTitleBonus(userQuery));
  }

  [Theory]
  [InlineData("10423", true)]
  [InlineData(" 7 ", true)]
  [InlineData("0", false)]
  [InlineData("-5", false)]
  [InlineData("12.5", false)]
  [InlineData("99999999999999999999", false)]
  [InlineData("10423 acme", false)]
  public void Build_WholeNumber_AlsoSearchesTheDocumentNumber(string userQuery, bool searchesNumber)
  {
    JsonArray fields = OpenSearchMainQuery.Build(userQuery)["simple_query_string"]!["fields"]!.AsArray(); // Set by Build.

    Assert.Equal(searchesNumber, fields.Any(f => f!.GetValue<string>() == OpenSearchFields.DocNumberField));
  }

  [Fact]
  public void Flags_LeaveOutFuzzySlopAndNear()
  {
    Assert.DoesNotContain("FUZZY", OpenSearchMainQuery.Flags, StringComparison.Ordinal);
    Assert.DoesNotContain("SLOP", OpenSearchMainQuery.Flags, StringComparison.Ordinal);
    Assert.DoesNotContain("NEAR", OpenSearchMainQuery.Flags, StringComparison.Ordinal);
    Assert.DoesNotContain("ALL", OpenSearchMainQuery.Flags, StringComparison.Ordinal);
  }
}