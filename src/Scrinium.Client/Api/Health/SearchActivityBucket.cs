namespace Scrinium.Client.Api.Health;

/// <summary>The search calls that ended in one bucket of <see cref="SearchActivityReport"/> (ADMIN-4).</summary>
/// <param name="Start">When it starts (UTC).</param>
/// <param name="Searches">Result pages and "documents like this one".</param>
/// <param name="FilterCounts">The filter panel's counts.</param>
public sealed record SearchActivityBucket(DateTime Start, SearchGroupTotals Searches, SearchGroupTotals FilterCounts);