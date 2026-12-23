namespace Scrinium.Client.Api.Health;

/// <summary>Dead deliveries with the same reason (ADMIN-1).</summary>
/// <param name="Key">The reason with ids and numbers replaced; retries the group.</param>
/// <param name="Sample">The newest error as written.</param>
/// <param name="Count">How many deliveries.</param>
/// <param name="FirstSeen">The oldest one's event time (UTC).</param>
/// <param name="LastSeen">The newest one's event time (UTC).</param>
/// <param name="MessageTypes">The event types in the group.</param>
public sealed record DeadLetterGroup(
  string Key,
  string Sample,
  int Count,
  DateTime FirstSeen,
  DateTime LastSeen,
  IReadOnlyList<string> MessageTypes);