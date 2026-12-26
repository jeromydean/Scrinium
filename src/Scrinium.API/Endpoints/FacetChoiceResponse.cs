namespace Scrinium.API.Endpoints;

/// <summary>A named date choice's count (WORK-1), e.g. <c>overdue</c>.</summary>
public sealed record FacetChoiceResponse(string Choice, long Count);