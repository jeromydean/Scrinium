namespace Scrinium.Client.Health;

/// <summary>One poll's numbers for the System status page's live chart (ADMIN-1), kept in memory only.</summary>
/// <param name="At">When the API took them.</param>
/// <param name="LocalAt">The same moment in the clock's local time zone, for the chart's axis.</param>
/// <param name="IndexBacklog">Changes waiting for the search index.</param>
/// <param name="JobsWaiting">Processing jobs waiting.</param>
/// <param name="JobsRunning">Processing jobs running.</param>
public sealed record LivePoint(DateTimeOffset At, DateTime LocalAt, int IndexBacklog, int JobsWaiting, int JobsRunning);