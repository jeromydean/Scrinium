using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>Failed uploads with the same stage and reason (ADMIN-1). The reason has ids, numbers and quoted values replaced.</summary>
/// <param name="Stage">The stage they failed at.</param>
/// <param name="Reason">The reason's key.</param>
/// <param name="Count">How many uploads.</param>
/// <param name="FirstSeen">The first failure (UTC).</param>
/// <param name="LastSeen">The last failure (UTC).</param>
public sealed record FailureGroupResponse(string Stage, string Reason, int Count, DateTime FirstSeen, DateTime LastSeen)
{
  /// <summary>Maps a group.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="group"/> is null.</exception>
  public static FailureGroupResponse From(FailureGroup group)
  {
    ArgumentNullException.ThrowIfNull(group);
    return new FailureGroupResponse(HealthNames.Of(group.Stage), group.Key, group.Count, group.FirstSeen, group.LastSeen);
  }
}