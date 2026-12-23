namespace Scrinium.API.Endpoints;

/// <summary>How many uploads each filter shows the caller.</summary>
/// <param name="All">Every visible upload.</param>
/// <param name="InProgress">Those still being processed.</param>
/// <param name="Failed">Those that failed.</param>
/// <param name="Mine">The caller's own.</param>
public sealed record UploadCountsResponse(int All, int InProgress, int Failed, int Mine);