namespace Scrinium.Client.Api;

/// <summary>One bar of <see cref="FacetHistogram"/>.</summary>
/// <param name="Start">The period's first day.</param>
/// <param name="Count">How many documents were uploaded in the period.</param>
public sealed record FacetHistogramBucket(DateOnly Start, long Count);