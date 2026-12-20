using Microsoft.Extensions.Hosting;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Worker;

/// <summary>Runs <see cref="PostgresOutboxSignal.ListenAsync"/> for as long as the Worker runs.</summary>
public sealed class OutboxSignalListener : BackgroundService
{
  private readonly PostgresOutboxSignal _signal;

  public OutboxSignalListener(PostgresOutboxSignal signal)
  {
    ArgumentNullException.ThrowIfNull(signal);
    _signal = signal;
  }

  protected override Task ExecuteAsync(CancellationToken stoppingToken) => _signal.ListenAsync(stoppingToken);
}