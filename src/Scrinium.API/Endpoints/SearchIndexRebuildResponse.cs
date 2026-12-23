using Scrinium.Core.Search;

namespace Scrinium.API.Endpoints;

/// <summary>One search index rebuild in the admin API (ADMIN-1).</summary>
/// <param name="Id">The rebuild's id.</param>
/// <param name="State"><c>requested</c>, <c>building</c>, <c>finishing</c>, <c>done</c>, <c>failed</c> or <c>cancelled</c>.</param>
/// <param name="TargetIndex">The new concrete index, once named.</param>
/// <param name="Shards">Primary shards of the new index.</param>
/// <param name="Replicas">Replicas the new index gets when copied.</param>
/// <param name="RequestedBy">The principal who asked for it.</param>
/// <param name="RequestedByName">Their name, or <c>null</c> when unknown.</param>
/// <param name="RequestedAt">When it was asked for (UTC).</param>
/// <param name="StartedAt">When the new index was created (UTC).</param>
/// <param name="FinishedAt">When it ended (UTC).</param>
/// <param name="Done">Sheets copied so far.</param>
/// <param name="Total">Sheets to copy, counted when it started.</param>
/// <param name="RatePerSecond">Sheets copied per second since it started.</param>
/// <param name="LastError">Why it failed.</param>
/// <param name="CancelRequested"><c>true</c> once an admin asked to cancel it.</param>
public sealed record SearchIndexRebuildResponse(
  Guid Id,
  string State,
  string? TargetIndex,
  int Shards,
  int Replicas,
  Guid RequestedBy,
  string? RequestedByName,
  DateTime RequestedAt,
  DateTime? StartedAt,
  DateTime? FinishedAt,
  long Done,
  long Total,
  double RatePerSecond,
  string? LastError,
  bool CancelRequested)
{
  /// <summary>Builds the response at <paramref name="now"/> (for the rate), with the name of whoever asked for it.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="rebuild"/> is null.</exception>
  public static SearchIndexRebuildResponse From(SearchIndexRebuild rebuild, DateTime now, string? requestedByName)
  {
    ArgumentNullException.ThrowIfNull(rebuild);
    return new SearchIndexRebuildResponse(
      rebuild.Id.Value,
      HealthNames.Of(rebuild.State),
      rebuild.TargetIndex,
      rebuild.Shards,
      rebuild.Replicas,
      rebuild.RequestedBy.Value,
      requestedByName,
      rebuild.RequestedAt,
      rebuild.StartedAt,
      rebuild.FinishedAt,
      rebuild.Done,
      rebuild.Total,
      Math.Round(rebuild.RatePerSecond(now), 1),
      rebuild.LastError,
      rebuild.CancelRequested);
  }
}