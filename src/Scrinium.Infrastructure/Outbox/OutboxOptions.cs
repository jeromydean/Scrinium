namespace Scrinium.Infrastructure.Outbox;

/// <summary>How the Worker reads the outbox. Bound from the <c>Outbox</c> configuration section.</summary>
public sealed class OutboxOptions
{
  /// <summary>The configuration section these options are bound from.</summary>
  public const string SectionName = "Outbox";

  /// <summary>The most deliveries one consumer claims at once. When a claim comes back full, the Worker goes again at once.</summary>
  public int BatchSize { get; set; } = 100;

  /// <summary>How long a claim is held. A Worker that dies leaves its claims until they run out.</summary>
  public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(2);

  /// <summary>
  /// The longest the Worker waits after a batch that wasn't full. A notification from the database
  /// ends the wait sooner; without one (or while its connection is down) this is the poll interval.
  /// </summary>
  public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

  /// <summary>How long an event every consumer has processed is kept before retention deletes it.</summary>
  public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);
}