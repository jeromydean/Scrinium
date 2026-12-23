namespace Scrinium.Core.Health;

/// <summary>Dead outbox deliveries that failed for the same reason (ADMIN-1, <see cref="ErrorGroups"/>).</summary>
/// <param name="Key">The reason with ids, numbers and quoted values replaced.</param>
/// <param name="Sample">The newest error of the group as it was written.</param>
/// <param name="Count">How many deliveries.</param>
/// <param name="FirstSeen">When the oldest one's event was written (UTC).</param>
/// <param name="LastSeen">When the newest one's event was written (UTC).</param>
/// <param name="MessageTypes">The event types in the group.</param>
public sealed record DeadLetterGroup(string Key, string Sample, int Count, DateTime FirstSeen, DateTime LastSeen, IReadOnlyList<string> MessageTypes);