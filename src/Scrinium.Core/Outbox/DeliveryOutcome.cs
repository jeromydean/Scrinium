using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Outbox;

/// <summary>The result of one message in a consumer's batch.</summary>
/// <param name="MessageId">The message the outcome is for.</param>
/// <param name="Result">What became of the message.</param>
/// <param name="Error">Why it failed; <c>null</c> when it didn't.</param>
public sealed record DeliveryOutcome(Identity MessageId, DeliveryResult Result, string? Error)
{
  /// <summary>Whether the consumer finished the message.</summary>
  public bool Succeeded => Result == DeliveryResult.Succeeded;

  /// <summary>The message was handled.</summary>
  public static DeliveryOutcome Success(Identity messageId) => new(messageId, DeliveryResult.Succeeded, null);

  /// <summary>The message failed and should be retried.</summary>
  public static DeliveryOutcome Failure(Identity messageId, string error)
  {
    ArgumentNullException.ThrowIfNull(error);
    return new(messageId, DeliveryResult.Failed, error);
  }

  /// <summary>The message wasn't tried and waits for another batch, without using up an attempt.</summary>
  public static DeliveryOutcome Postponed(Identity messageId) => new(messageId, DeliveryResult.Postponed, null);
}