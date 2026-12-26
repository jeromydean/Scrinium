namespace Scrinium.Client.Api;

/// <summary>One status's count in <see cref="SearchFacets"/> (WORK-1).</summary>
/// <param name="Id">The status, or <c>null</c> for "No status".</param>
/// <param name="Count">How many documents have it among the matches.</param>
public sealed record FacetStatus(Guid? Id, long Count);