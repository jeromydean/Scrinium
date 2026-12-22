namespace Scrinium.Client.Api;

/// <summary>One page of a bundle that matched the search.</summary>
/// <param name="SheetId">The matching sheet's id.</param>
/// <param name="PageNumber">Its 1-based page number in the bundle.</param>
public sealed record MatchingPage(Guid SheetId, int PageNumber);