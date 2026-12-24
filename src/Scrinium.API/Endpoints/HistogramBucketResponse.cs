namespace Scrinium.API.Endpoints;

/// <summary>One histogram bucket: its first day (<c>yyyy-MM-dd</c>) and how many documents were uploaded in its period.</summary>
public sealed record HistogramBucketResponse(string Start, long Count);