using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>One dead outbox delivery (ADMIN-1).</summary>
/// <param name="MessageId">Its event's id; with <paramref name="Consumer"/> it names the delivery.</param>
/// <param name="Consumer">The consumer it was for.</param>
/// <param name="MessageType">Its event's type.</param>
/// <param name="EntityId">The sheet or bundle the event is about, or <c>null</c>.</param>
/// <param name="BundleId">The sheet's bundle for sheet events, or <c>null</c>.</param>
/// <param name="Attempts">How often it was tried.</param>
/// <param name="Error">The last attempt's error.</param>
/// <param name="CreatedAt">When the event was written (UTC).</param>
public sealed record DeadLetterResponse(Guid MessageId, string Consumer, string MessageType, Guid? EntityId, Guid? BundleId, int Attempts, string? Error, DateTime CreatedAt)
{
  /// <summary>Maps a dead delivery.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="deadLetter"/> is null.</exception>
  public static DeadLetterResponse From(DeadLetter deadLetter)
  {
    ArgumentNullException.ThrowIfNull(deadLetter);
    return new DeadLetterResponse(
      deadLetter.MessageId.Value,
      deadLetter.Consumer,
      deadLetter.MessageType,
      deadLetter.EntityId?.Value,
      deadLetter.BundleId?.Value,
      deadLetter.Attempts,
      deadLetter.Error,
      deadLetter.CreatedAt);
  }
}