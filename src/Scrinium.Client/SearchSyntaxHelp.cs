namespace Scrinium.Client;

/// <summary>
/// The search box's syntax help (UI-15): one entry per form the search understands, as the API's
/// <c>q</c> parameter describes it. The one place this wording lives.
/// </summary>
public static class SearchSyntaxHelp
{
  /// <summary>The search box's tooltip.</summary>
  public const string ToolTip = "Search documents. F1 or ? for syntax help";

  /// <summary>The line under the entries: where words match, and the operator rule.</summary>
  public const string Note =
    "Searches page text, file name, title, author, subject and keywords. Words may be on different pages; a phrase must be on one page. "
    + "Leaving out a word leaves out every document that has it on any page. A number alone also finds that document number. Operators are uppercase.";

  /// <summary>Every entry, in the order the help shows them.</summary>
  public static IReadOnlyList<SearchSyntaxEntry> Entries { get; } =
  [
    new("All words, on any page", "harbor street"),
    new("Either word", "lease OR rental"),
    new("Leave out a word", "-draft  or  NOT draft"),
    new("Exact phrase, on one page", "\"harbor street\""),
    new("Starts with", "harb*"),
    new("Group", "(lease OR rental) -draft"),
  ];
}