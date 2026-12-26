using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Infrastructure.Tests;

public sealed class SearchQueryTermsTests
{
  [Theory]
  [InlineData("acme warranty", "acme warranty", "acme warranty")]
  [InlineData("acme  Acme warranty", "acme Acme warranty", "acme warranty")]
  [InlineData("acme", "acme", "")]
  [InlineData("acme -draft", "acme", "")]
  [InlineData("acme warranty NOT draft", "acme warranty", "acme warranty")]
  [InlineData("acme --draft", "acme draft", "acme draft")]
  [InlineData("acme -(draft copy) warranty", "acme warranty", "acme warranty")]
  [InlineData("acme NOT (draft OR copy) warranty", "acme warranty", "acme warranty")]
  [InlineData("acme (beta (gamma))", "acme beta gamma", "acme beta gamma")]
  [InlineData("acme -\"final draft\" warranty", "acme warranty", "acme warranty")]
  [InlineData("\"total due\"", "\"total due\"", "")]
  [InlineData("\"total due\" acme", "\"total due\" acme", "total due acme")]
  [InlineData("acme OR beta", "acme beta", "")]
  [InlineData("acme AND beta", "acme beta", "acme beta")]
  [InlineData("acme warr*", "acme warr*", "")]
  [InlineData("acme warr* beta", "acme warr* beta", "acme beta")]
  [InlineData("acme \"unclosed beta", "acme unclosed beta", "acme unclosed beta")]
  [InlineData("(acme beta", "acme beta", "acme beta")]
  [InlineData("e-mail address", "e-mail address", "e-mail address")]
  [InlineData("acme \\-draft", "acme \\-draft", "acme -draft")]
  public void Parse_Text_KeepsWhatIsSearchedForAndTheWordsThatRankTogether(string userQuery, string pageText, string together)
  {
    SearchQueryTerms terms = SearchQueryTerms.Parse(userQuery);

    Assert.Equal(pageText, terms.PageText);
    Assert.Equal(together, string.Join(' ', terms.TogetherWords));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("   ")]
  [InlineData("-draft")]
  [InlineData("NOT (draft OR copy)")]
  [InlineData("\"\"")]
  [InlineData("+ |")]
  [InlineData("\\")]
  public void Parse_NothingToFind_HasNoPageTextAndNoWords(string? userQuery)
  {
    SearchQueryTerms terms = SearchQueryTerms.Parse(userQuery);

    Assert.Null(terms.PageText);
    Assert.Empty(terms.TogetherWords);
  }
}