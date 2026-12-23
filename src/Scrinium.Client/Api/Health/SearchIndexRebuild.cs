namespace Scrinium.Client.Api.Health;

/// <summary>One rebuild of the search index (ADMIN-1).</summary>
/// <param name="Id">Its id.</param>
/// <param name="State"><c>requested</c>, <c>building</c>, <c>finishing</c>, <c>done</c>, <c>failed</c> or <c>cancelled</c>.</param>
/// <param name="TargetIndex">The index it builds, or <c>null</c> before it starts.</param>
/// <param name="Shards">Primary shards of the new index.</param>
/// <param name="Replicas">Replicas of the new index.</param>
/// <param name="RequestedBy">The principal who started it.</param>
/// <param name="RequestedByName">Their name, or <c>null</c> when unknown.</param>
/// <param name="RequestedAt">When it was asked for (UTC).</param>
/// <param name="StartedAt">When the Worker started it (UTC).</param>
/// <param name="FinishedAt">When it ended (UTC).</param>
/// <param name="Done">Pages written.</param>
/// <param name="Total">Pages to write.</param>
/// <param name="RatePerSecond">Pages per second.</param>
/// <param name="LastError">Why it failed, or <c>null</c>.</param>
/// <param name="CancelRequested"><c>true</c> once cancelling was asked for.</param>
public sealed record SearchIndexRebuild(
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
  bool CancelRequested);