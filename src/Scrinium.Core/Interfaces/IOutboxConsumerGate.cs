namespace Scrinium.Core.Interfaces;

/// <summary>
/// Decides whether one outbox consumer may take work now (ADMIN-1, ISSUE-21). The dispatcher claims nothing for a
/// consumer while any of its gates is closed, so its deliveries wait without using up attempts.
/// </summary>
public interface IOutboxConsumerGate
{
  /// <summary>The consumer this gate holds back (<see cref="IOutboxConsumer.Name"/>).</summary>
  string Consumer { get; }

  /// <summary><c>true</c> when the consumer may claim deliveries now.</summary>
  Task<bool> IsOpenAsync(CancellationToken ct = default);
}