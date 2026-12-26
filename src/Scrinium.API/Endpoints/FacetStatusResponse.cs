namespace Scrinium.API.Endpoints;

/// <summary>A status option's count (WORK-1); <paramref name="Id"/> <c>null</c> is "No status".</summary>
public sealed record FacetStatusResponse(Guid? Id, long Count);