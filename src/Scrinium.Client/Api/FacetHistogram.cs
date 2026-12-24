namespace Scrinium.Client.Api;

/// <summary>The uploads histogram of <see cref="SearchFacets"/>: one bucket per period, empty periods included.</summary>
/// <param name="Interval">The period of each bucket: <c>day</c>, <c>week</c> or <c>month</c>.</param>
/// <param name="TimeZone">The time zone the days are counted in.</param>
/// <param name="Buckets">The buckets, oldest first.</param>
public sealed record FacetHistogram(string Interval, string TimeZone, IReadOnlyList<FacetHistogramBucket> Buckets);