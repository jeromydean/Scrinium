namespace Scrinium.API.Endpoints;

/// <summary>One page of a bundle that matched the search.</summary>
/// <param name="SheetId">The matching sheet.</param>
/// <param name="PageNumber">Its 1-based page number in the bundle.</param>
public sealed record MatchingPageResponse(Guid SheetId, int PageNumber);