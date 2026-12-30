namespace Scrinium.Core.Outbox;

/// <summary>What became of one message in a consumer's batch.</summary>
public enum DeliveryResult
{
  /// <summary>The consumer finished the message.</summary>
  Succeeded,

  /// <summary>The attempt failed; it counts, and the message is retried after a wait.</summary>
  Failed,

  /// <summary>
  /// The consumer didn't get to the message (ISSUE-21): what it writes to is unreachable, or the batch was full. No
  /// attempt is counted and the message is claimable again at once.
  /// </summary>
  Postponed,
}