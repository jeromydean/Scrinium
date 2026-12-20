namespace Scrinium.Core.Outbox;

/// <summary>What one retention run did.</summary>
/// <param name="DeletedEvents">The number of events deleted (their deliveries went with them).</param>
/// <param name="DeadLetters">The number of deliveries that failed too often to be claimed again.</param>
public sealed record OutboxRetentionResult(int DeletedEvents, int DeadLetters);