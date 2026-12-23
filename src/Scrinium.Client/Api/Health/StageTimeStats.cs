namespace Scrinium.Client.Api.Health;

/// <summary>How long one stage took (ADMIN-1).</summary>
/// <param name="Stage">The stage, e.g. <c>convert</c>.</param>
/// <param name="MedianSeconds">The median, in seconds.</param>
/// <param name="P95Seconds">The 95th percentile, in seconds.</param>
/// <param name="Count">How many times it finished.</param>
public sealed record StageTimeStats(string Stage, double MedianSeconds, double P95Seconds, int Count);