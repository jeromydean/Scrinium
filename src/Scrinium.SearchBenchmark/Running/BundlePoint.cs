using Scrinium.SearchBenchmark.Queries;

namespace Scrinium.SearchBenchmark.Running;

/// <summary>One data point of the bundles suite: a query kind and a profile, on both indexes.</summary>
/// <param name="Kind">The query kind.</param>
/// <param name="Profile">The user profile.</param>
/// <param name="TodayTook">Today's request: OpenSearch's own times.</param>
/// <param name="TodayRoundTrip">Today's request: round trips.</param>
/// <param name="TodayHits">Today's mean number of bundles found.</param>
/// <param name="FirstTook">The first request on bundle entries, or the facets request.</param>
/// <param name="SecondTook">The second request on sheets; 0 when none was needed.</param>
/// <param name="BothTook">Both requests' times added up.</param>
/// <param name="BothRoundTrip">Both requests' round trips added up.</param>
/// <param name="BundleHits">The mean number of bundles found on bundle entries.</param>
public sealed record BundlePoint(
  BundleQueryKind Kind,
  UserProfile Profile,
  LatencySummary TodayTook,
  LatencySummary TodayRoundTrip,
  double TodayHits,
  LatencySummary FirstTook,
  LatencySummary SecondTook,
  LatencySummary BothTook,
  LatencySummary BothRoundTrip,
  double BundleHits);