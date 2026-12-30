namespace Scrinium.Client.Tests;

public sealed class SearchSyntaxHelpTests
{
  [Fact]
  public void Entries_EveryForm_IsListedWithItsExample()
  {
    Assert.Equal(
      [
        ("All words, on any sheet", "harbor street"),
        ("Either word", "lease OR rental"),
        ("Leave out a word", "-draft  or  NOT draft"),
        ("Exact phrase, on one sheet", "\"harbor street\""),
        ("Starts with", "harb*"),
        ("Group", "(lease OR rental) -draft"),
      ],
      SearchSyntaxHelp.Entries.Select(e => (e.Label, e.Example)));
  }

  [Fact]
  public void Note_SaysWhereWordsMatchAndThatOperatorsAreUppercase()
  {
    Assert.Contains("sheet text, file name, title, author, subject and keywords", SearchSyntaxHelp.Note, StringComparison.Ordinal);
    Assert.Contains("Words may be on different sheets; a phrase must be on one sheet", SearchSyntaxHelp.Note, StringComparison.Ordinal);
    Assert.Contains("leaves out every bundle that has it on any sheet", SearchSyntaxHelp.Note, StringComparison.Ordinal);
    Assert.Contains("Operators are uppercase", SearchSyntaxHelp.Note, StringComparison.Ordinal);
    Assert.Contains("F1", SearchSyntaxHelp.ToolTip, StringComparison.Ordinal);
  }
}