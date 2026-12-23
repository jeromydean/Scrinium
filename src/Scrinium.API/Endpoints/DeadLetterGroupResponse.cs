using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>Dead outbox deliveries with the same reason (ADMIN-1).</summary>
/// <param name="Key">The reason with ids, numbers and quoted values replaced; pass it to list or retry the group.</param>
/// <param name="Sample">The newest error of the group as written.</param>
/// <param name="Count">How many deliveries.</param>
/// <param name="FirstSeen">The oldest one's event time (UTC).</param>
/// <param name="LastSeen">The newest one's event time (UTC).</param>
/// <param name="MessageTypes">The event types in the group.</param>
public sealed record DeadLetterGroupResponse(string Key, string Sample, int Count, DateTime FirstSeen, DateTime LastSeen, IReadOnlyList<string> MessageTypes)
{
  /// <summary>Maps a group.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="group"/> is null.</exception>
  public static DeadLetterGroupResponse From(DeadLetterGroup group)
  {
    ArgumentNullException.ThrowIfNull(group);
    return new DeadLetterGroupResponse(group.Key, group.Sample, group.Count, group.FirstSeen, group.LastSeen, group.MessageTypes);
  }
}