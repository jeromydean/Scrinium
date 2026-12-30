using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One consumer's progress on one outbox event: claimed with a lease, then completed or failed.
/// Created by <see cref="OutboxMessage"/> for every consumer subscribed to its type.
/// </summary>
public sealed class OutboxDelivery
{
  /// <summary>The maximum stored length of <see cref="Consumer"/>.</summary>
  public const int MaxConsumerLength = 100;

  /// <summary>The maximum stored length of <see cref="LockedBy"/>.</summary>
  public const int MaxLockedByLength = 200;

  /// <summary>The maximum stored length of <see cref="LastError"/>.</summary>
  public const int MaxErrorLength = 2000;

  /// <summary>The event this delivery belongs to.</summary>
  public Identity MessageId { get; private set; } = default!;

  /// <summary>The name of the consumer this delivery is for (see <c>OutboxSubscriptions</c>).</summary>
  public string Consumer { get; private set; } = string.Empty;

  /// <summary>Copied from the event, so deliveries can be claimed oldest first without a join.</summary>
  public DateTime CreatedAt { get; private set; }

  /// <summary>The number of failed processing attempts.</summary>
  public int Attempts { get; private set; }

  /// <summary>The error from the most recent failed attempt.</summary>
  public string? LastError { get; private set; }

  /// <summary>When the delivery may be claimed again after a failure (ISSUE-21); <c>null</c> when it may be at once.</summary>
  public DateTime? NotBefore { get; private set; }

  /// <summary>When the current claim's lease runs out; <c>null</c> when nobody holds it.</summary>
  public DateTime? LockedUntil { get; private set; }

  /// <summary>The Worker holding the current claim; <c>null</c> when nobody holds it.</summary>
  public string? LockedBy { get; private set; }

  /// <summary>When the consumer finished this delivery; <c>null</c> while it is pending.</summary>
  public DateTime? ProcessedAt { get; private set; }

  private OutboxDelivery() { }

  /// <summary>Creates a pending delivery of an event to a consumer.</summary>
  /// <exception cref="ArgumentException"><paramref name="consumer"/> is empty or longer than <see cref="MaxConsumerLength"/>.</exception>
  public OutboxDelivery(Identity messageId, string consumer, DateTime createdAt)
  {
    ArgumentNullException.ThrowIfNull(messageId);
    ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
    if (consumer.Length > MaxConsumerLength)
    {
      throw new ArgumentException($"A consumer name is at most {MaxConsumerLength} characters.", nameof(consumer));
    }

    MessageId = messageId;
    Consumer = consumer;
    CreatedAt = createdAt;
  }

  /// <summary>Shortens an error to the length <see cref="LastError"/> can store.</summary>
  public static string TruncateError(string error)
  {
    ArgumentNullException.ThrowIfNull(error);
    return error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
  }
}