namespace Scrinium.Core.Models;

/// <summary>The uploads histogram of a facets answer (POC-6): one bucket per period, empty periods included.</summary>
/// <param name="Interval">The period of each bucket.</param>
/// <param name="Buckets">The buckets, oldest first.</param>
public sealed record UploadHistogram(HistogramInterval Interval, IReadOnlyList<HistogramBucket> Buckets);