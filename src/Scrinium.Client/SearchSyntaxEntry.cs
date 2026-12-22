namespace Scrinium.Client;

/// <summary>One row of the search syntax help.</summary>
/// <param name="Label">What the form does, e.g. "Exact phrase".</param>
/// <param name="Example">What to type, e.g. <c>"harbor street"</c>.</param>
public sealed record SearchSyntaxEntry(string Label, string Example);