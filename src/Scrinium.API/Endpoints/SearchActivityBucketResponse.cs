using Scrinium.Core.Search;

namespace Scrinium.API.Endpoints;

/// <summary>One bucket of <see cref="SearchActivityResponse"/> (ADMIN-4).</summary>
/// <param name="Start">When it starts (UTC).</param>
/// <param name="Searches">Result pages and "documents like this one".</param>
/// <param name="FilterCounts">The filter panel's counts.</param>
public sealed record SearchActivityBucketResponse(DateTime Start, SearchGroupTotalsResponse Searches, SearchGroupTotalsResponse FilterCounts)
{
  /// <summary>Maps <paramref name="bucket"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bucket"/> is null.</exception>
  public static SearchActivityBucketResponse From(SearchActivityBucket bucket)
  {
    ArgumentNullException.ThrowIfNull(bucket);
    return new SearchActivityBucketResponse(bucket.Start, SearchGroupTotalsResponse.From(bucket.Searches), SearchGroupTotalsResponse.From(bucket.FilterCounts));
  }
}