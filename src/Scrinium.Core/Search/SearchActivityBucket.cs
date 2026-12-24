namespace Scrinium.Core.Search;

/// <summary>The search calls that ended in one <see cref="SearchActivity.BucketLength"/> (ADMIN-4).</summary>
/// <param name="Start">When the bucket starts (UTC).</param>
/// <param name="Searches">Result pages and "documents like this one".</param>
/// <param name="FilterCounts">The filter panel's counts.</param>
public sealed record SearchActivityBucket(DateTime Start, SearchGroupTotals Searches, SearchGroupTotals FilterCounts);