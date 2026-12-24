using Scrinium.Core.Search;
using Scrinium.Infrastructure.Health;

namespace Scrinium.API.Endpoints;

/// <summary>The searches of the last 30 minutes in <c>GET /api/admin/health</c> (ADMIN-4), as counted by the API process that answers.</summary>
/// <param name="InstanceId">The process that counted them.</param>
/// <param name="Host">The machine it runs on.</param>
/// <param name="StartedAt">When it started (UTC): it knows nothing from before.</param>
/// <param name="BucketSeconds">How long each bucket is.</param>
/// <param name="Buckets">The completed buckets, oldest first, without gaps.</param>
public sealed record SearchActivityResponse(
  string InstanceId,
  string Host,
  DateTime StartedAt,
  int BucketSeconds,
  IReadOnlyList<SearchActivityBucketResponse> Buckets)
{
  /// <summary>Maps the window counted by the process <paramref name="identity"/>.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static SearchActivityResponse From(SearchActivityWindow window, HeartbeatIdentity identity)
  {
    ArgumentNullException.ThrowIfNull(window);
    ArgumentNullException.ThrowIfNull(identity);
    return new SearchActivityResponse(
      identity.InstanceId,
      identity.Host,
      identity.StartedAt,
      (int)window.BucketLength.TotalSeconds,
      window.Buckets.Select(SearchActivityBucketResponse.From).ToList());
  }
}