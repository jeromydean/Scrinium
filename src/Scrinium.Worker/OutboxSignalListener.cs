using Microsoft.Extensions.Hosting;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Worker;

/// <summary>Runs <see cref="PostgresNotifySignal.ListenAsync"/> for as long as the Worker runs.</summary>
public sealed class OutboxSignalListener : BackgroundService
{
  private readonly PostgresNotifySignal _signal;

  public OutboxSignalListener(PostgresNotifySignal signal)
  {
    ArgumentNullException.ThrowIfNull(signal);
    _signal = signal;
  }

  protected override Task ExecuteAsync(CancellationToken stoppingToken) => _signal.ListenAsync(stoppingToken);
}