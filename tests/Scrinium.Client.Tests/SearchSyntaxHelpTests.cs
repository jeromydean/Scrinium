namespace Scrinium.Client.Tests;

public sealed class SearchSyntaxHelpTests
{
  [Fact]
  public void Entries_EveryForm_IsListedWithItsExample()
  {
    Assert.Equal(
      [
        ("All words must match", "harbor street"),
        ("Either word", "lease OR rental"),
        ("Leave out a word", "-draft  or  NOT draft"),
        ("Exact phrase", "\"harbor street\""),
        ("Starts with", "harb*"),
        ("Group", "(lease OR rental) -draft"),
      ],
      SearchSyntaxHelp.Entries.Select(e => (e.Label, e.Example)));
  }

  [Fact]
  public void Note_SaysWhereWordsMatchAndThatOperatorsAreUppercase()
  {
    Assert.Contains("page text, file name, title, author, subject and keywords", SearchSyntaxHelp.Note, StringComparison.Ordinal);
    Assert.Contains("Operators are uppercase", SearchSyntaxHelp.Note, StringComparison.Ordinal);
    Assert.Contains("F1", SearchSyntaxHelp.ToolTip, StringComparison.Ordinal);
  }
}