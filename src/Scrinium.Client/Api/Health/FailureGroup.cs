namespace Scrinium.Client.Api.Health;

/// <summary>Failed uploads with the same stage and reason (ADMIN-1).</summary>
/// <param name="Stage">The stage they failed at.</param>
/// <param name="Reason">The reason.</param>
/// <param name="Count">How many uploads.</param>
/// <param name="FirstSeen">The first failure (UTC).</param>
/// <param name="LastSeen">The last failure (UTC).</param>
public sealed record FailureGroup(
  string Stage,
  string Reason,
  int Count,
  DateTime FirstSeen,
  DateTime LastSeen);