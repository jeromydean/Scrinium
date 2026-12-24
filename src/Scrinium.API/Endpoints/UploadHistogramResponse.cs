namespace Scrinium.API.Endpoints;

/// <summary>The uploads histogram: one bucket per period, empty periods included, oldest first.</summary>
/// <param name="Interval"><c>day</c>, <c>week</c> (Monday to Sunday) or <c>month</c>.</param>
/// <param name="TimeZone">The IANA time zone of the periods.</param>
/// <param name="Buckets">The buckets.</param>
public sealed record UploadHistogramResponse(string Interval, string TimeZone, IReadOnlyList<HistogramBucketResponse> Buckets);