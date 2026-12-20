using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Outbox;

/// <summary>The result of one message in a consumer's batch.</summary>
/// <param name="MessageId">The message the outcome is for.</param>
/// <param name="Succeeded">Whether the consumer finished the message.</param>
/// <param name="Error">Why it failed; <c>null</c> when it succeeded.</param>
public sealed record DeliveryOutcome(Identity MessageId, bool Succeeded, string? Error)
{
  /// <summary>The message was handled.</summary>
  public static DeliveryOutcome Success(Identity messageId) => new(messageId, true, null);

  /// <summary>The message failed and should be retried.</summary>
  public static DeliveryOutcome Failure(Identity messageId, string error)
  {
    ArgumentNullException.ThrowIfNull(error);
    return new(messageId, false, error);
  }
}