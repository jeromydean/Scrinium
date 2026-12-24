namespace Scrinium.Core.Models;

/// <summary>One bar of the uploads histogram (POC-6).</summary>
/// <param name="Start">The first day of the bar's period, in the request's time zone.</param>
/// <param name="Count">How many bundles were uploaded in the period.</param>
public sealed record HistogramBucket(DateOnly Start, long Count);