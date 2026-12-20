namespace Scrinium.Client.Api;

/// <summary>One piece of a search hit's snippet: plain text, or text that matched the query.</summary>
/// <param name="Text">The text of this piece.</param>
/// <param name="Match"><c>true</c> when this piece matched the query.</param>
public sealed record SnippetPart(string Text, bool Match);