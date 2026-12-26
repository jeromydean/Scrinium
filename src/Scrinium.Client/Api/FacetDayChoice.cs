namespace Scrinium.Client.Api;

/// <summary>One named day choice's count in <see cref="SearchFacets"/> (WORK-1).</summary>
/// <param name="Choice">One of <see cref="DayChoiceNames"/>.</param>
/// <param name="Count">How many documents match it.</param>
public sealed record FacetDayChoice(string Choice, long Count);