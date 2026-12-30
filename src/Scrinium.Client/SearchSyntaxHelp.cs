namespace Scrinium.Client;

/// <summary>
/// The search box's syntax help (UI-15): one entry per form the search understands, as the API's
/// <c>q</c> parameter describes it. The one place this wording lives.
/// </summary>
public static class SearchSyntaxHelp
{
  /// <summary>The search box's tooltip.</summary>
  public const string ToolTip = "Search bundles. F1 or ? for syntax help";

  /// <summary>The line under the entries: where words match, and the operator rule.</summary>
  public const string Note =
    "Searches sheet text, file name, title, author, subject and keywords. Words may be on different sheets; a phrase must be on one sheet. "
    + "Leaving out a word leaves out every bundle that has it on any sheet. A number alone also finds that document number. Operators are uppercase.";

  /// <summary>Every entry, in the order the help shows them.</summary>
  public static IReadOnlyList<SearchSyntaxEntry> Entries { get; } =
  [
    new("All words, on any sheet", "harbor street"),
    new("Either word", "lease OR rental"),
    new("Leave out a word", "-draft  or  NOT draft"),
    new("Exact phrase, on one sheet", "\"harbor street\""),
    new("Starts with", "harb*"),
    new("Group", "(lease OR rental) -draft"),
  ];
}