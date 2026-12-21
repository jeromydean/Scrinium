using Microsoft.Extensions.Hosting;
using Scrinium.Infrastructure.Outbox;

namespace Scrinium.Processing;

/// <summary>Runs <see cref="PostgresNotifySignal.ListenAsync"/> for as long as the processing worker runs.</summary>
public sealed class NotifySignalListener : BackgroundService
{
  private readonly PostgresNotifySignal _signal;

  public NotifySignalListener(PostgresNotifySignal signal)
  {
    ArgumentNullException.ThrowIfNull(signal);
    _signal = signal;
  }

  protected override Task ExecuteAsync(CancellationToken stoppingToken) => _signal.ListenAsync(stoppingToken);
}