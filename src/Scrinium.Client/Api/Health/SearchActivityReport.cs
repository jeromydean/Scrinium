namespace Scrinium.Client.Api.Health;

/// <summary>The searches of the last 30 minutes (ADMIN-4), as counted by the API process that answered.</summary>
/// <param name="InstanceId">The process that counted them.</param>
/// <param name="Host">The machine it runs on.</param>
/// <param name="StartedAt">When it started (UTC): it knows nothing from before.</param>
/// <param name="BucketSeconds">How long each bucket is.</param>
/// <param name="Buckets">The completed buckets, oldest first, without gaps.</param>
public sealed record SearchActivityReport(
  string InstanceId,
  string Host,
  DateTime StartedAt,
  int BucketSeconds,
  IReadOnlyList<SearchActivityBucket> Buckets);