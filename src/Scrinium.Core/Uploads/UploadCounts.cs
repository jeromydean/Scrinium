namespace Scrinium.Core.Uploads;

/// <summary>How many uploads each filter of the list shows to the caller.</summary>
/// <param name="All">Every visible upload.</param>
/// <param name="InProgress">Visible uploads still being processed.</param>
/// <param name="Failed">Visible uploads that failed.</param>
/// <param name="Mine">The caller's own visible uploads.</param>
public sealed record UploadCounts(int All, int InProgress, int Failed, int Mine);