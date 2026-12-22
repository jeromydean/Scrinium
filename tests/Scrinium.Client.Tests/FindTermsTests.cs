using Scrinium.Client.Viewing;

namespace Scrinium.Client.Tests;

public class FindTermsTests
{
  [Theory]
  [InlineData("harbor street", new[] { "harbor", "street" })]
  [InlineData("\"harbor street\"", new[] { "harbor street" })]
  [InlineData("\"harbor   street\" lease", new[] { "harbor street", "lease" })]
  [InlineData("lease OR rental", new[] { "lease", "rental" })]
  [InlineData("lease AND rental", new[] { "lease", "rental" })]
  [InlineData("lease -draft", new[] { "lease" })]
  [InlineData("lease NOT draft", new[] { "lease" })]
  [InlineData("lease -\"draft copy\" rent", new[] { "lease", "rent" })]
  [InlineData("harb*", new[] { "harb" })]
  [InlineData("(lease OR rental) -draft", new[] { "lease", "rental" })]
  [InlineData("+lease", new[] { "lease" })]
  [InlineData("Lease lease LEASE", new[] { "Lease" })]
  [InlineData("\"unclosed phrase", new[] { "unclosed phrase" })]
  [InlineData("caf\u00e9", new[] { "caf\u00e9" })]
  [InlineData("or and not", new[] { "or", "and", "not" })]
  public void Parse_Query_ReturnsTheWordsAndPhrasesToMark(string query, string[] expected)
  {
    Assert.Equal(expected, FindTerms.Parse(query));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("*")]
  [InlineData("-draft")]
  [InlineData("OR AND")]
  [InlineData("\"\"")]
  public void Parse_NothingToMark_ReturnsNone(string? query)
  {
    Assert.Empty(FindTerms.Parse(query));
  }
}