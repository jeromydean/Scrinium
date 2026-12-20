using Scrinium.Core.Models;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Tests;

public class SearchSnippetTests
{
  [Fact]
  public void Parse_NoMarkers_ReturnsOnePlainPart()
  {
    Assert.Equal([new SearchSnippetPart("plain text", false)], SearchSnippet.Parse("plain text"));
  }

  [Fact]
  public void Parse_SeveralMatches_AlternatesPlainAndMatchingParts()
  {
    IReadOnlyList<SearchSnippetPart> parts = SearchSnippet.Parse("the \uE000acme\uE001 and \uE000invoice\uE001 total");

    Assert.Equal(
      [new("the ", false), new("acme", true), new(" and ", false), new("invoice", true), new(" total", false)],
      parts);
  }

  [Theory]
  [InlineData("\uE000start\uE001 rest", "start", true)]
  [InlineData("rest \uE000end\uE001", "end", true)]
  public void Parse_MarkerAtStartOrEnd_HasNoEmptyParts(string highlighted, string matched, bool match)
  {
    IReadOnlyList<SearchSnippetPart> parts = SearchSnippet.Parse(highlighted);

    Assert.Equal(2, parts.Count);
    Assert.Contains(new SearchSnippetPart(matched, match), parts);
    Assert.DoesNotContain(parts, p => p.Text.Length == 0);
  }

  [Fact]
  public void Parse_MissingEndMarker_MatchesToTheEnd()
  {
    Assert.Equal([new("a ", false), new("b", true)], SearchSnippet.Parse("a \uE000b"));
  }

  [Fact]
  public void Parse_EmptyString_ReturnsNoParts()
  {
    Assert.Empty(SearchSnippet.Parse(string.Empty));
  }

  [Fact]
  public void Parse_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SearchSnippet.Parse(null!)); // null! tests the guard.
  }

  [Fact]
  public void StripMarkers_TextWithMarkers_RemovesOnlyTheMarkers()
  {
    Assert.Equal("ab c", SearchSnippet.StripMarkers("\uE000a\uE001b \uE001c\uE000"));
  }
}