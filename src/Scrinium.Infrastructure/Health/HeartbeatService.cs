using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Health;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Health;

/// <summary>
/// Writes this process's heartbeat every <see cref="HealthOptions.HeartbeatInterval"/> (ADMIN-1): its version,
/// host, start time, the latest migration it knows, what it is busy with and the results of its own dependency
/// checks. On a clean shutdown it marks the row stopped, so a stopped process isn't reported as silent. In the
/// Worker it also deletes heartbeats not seen for <see cref="HealthOptions.HeartbeatRetention"/>, at most hourly.
/// </summary>
public sealed partial class HeartbeatService : BackgroundService
{
  /// <summary>The least time between two prunes.</summary>
  public static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);

  /// <summary>How long the stop mark may take before shutdown goes on without it.</summary>
  public static readonly TimeSpan StopMarkTimeout = TimeSpan.FromSeconds(5);

  private readonly IServiceScopeFactory _scopeFactory;
  private readonly HeartbeatIdentity _identity;
  private readonly CurrentWork _work;
  private readonly TimeProvider _timeProvider;
  private readonly HealthOptions _options;
  private readonly ILogger<HeartbeatService> _logger;
  private DateTimeOffset? _lastPrune;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public HeartbeatService(
    IServiceScopeFactory scopeFactory,
    HeartbeatIdentity identity,
    CurrentWork work,
    TimeProvider timeProvider,
    IOptions<HealthOptions> options,
    ILogger<HeartbeatService> logger)
  {
    ArgumentNullException.ThrowIfNull(scopeFactory);
    ArgumentNullException.ThrowIfNull(identity);
    ArgumentNullException.ThrowIfNull(work);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _scopeFactory = scopeFactory;
    _identity = identity;
    _work = work;
    _timeProvider = timeProvider;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>Runs the checks once and writes the heartbeat. A failure is logged, never thrown.</summary>
  public async Task BeatAsync(CancellationToken ct)
  {
    try
    {
      using (IServiceScope scope = _scopeFactory.CreateScope())
      {
        HealthReport health = await scope.ServiceProvider.GetRequiredService<HealthCheckService>().CheckHealthAsync(ct);
        IReadOnlyList<CheckedDependency> checks = HealthReportMapper.ToChecks(health, _options);
        HeartbeatReport report = new(
          _identity.InstanceId,
          _identity.Service,
          _identity.Host,
          _identity.Version,
          _identity.StartedAt,
          _timeProvider.GetUtcNow().UtcDateTime,
          ScriniumMigrations.LatestKnown,
          checks,
          _work.Describe());
        IHeartbeatRepository heartbeats = scope.ServiceProvider.GetRequiredService<IHeartbeatRepository>();
        await heartbeats.UpsertAsync(report, ct);
        await PruneIfDueAsync(heartbeats, ct);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Shutting down.
    }
    catch (Exception ex)
    {
      LogBeatFailed(_logger, ex, _identity.InstanceId);
    }
  }

  /// <inheritdoc />
  public override async Task StopAsync(CancellationToken cancellationToken)
  {
    await base.StopAsync(cancellationToken);
    using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
    {
      limit.CancelAfter(StopMarkTimeout);
      try
      {
        using (IServiceScope scope = _scopeFactory.CreateScope())
        {
          await scope.ServiceProvider.GetRequiredService<IHeartbeatRepository>().MarkStoppedAsync(_identity.InstanceId, limit.Token);
        }
      }
      catch (Exception ex)
      {
        // The row then turns silent after a few intervals instead of stopped.
        LogStopMarkFailed(_logger, ex, _identity.InstanceId);
      }
    }
  }

  /// <inheritdoc />
  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    while (!stoppingToken.IsCancellationRequested)
    {
      await BeatAsync(stoppingToken);
      try
      {
        await Task.Delay(_options.HeartbeatInterval, _timeProvider, stoppingToken);
      }
      catch (OperationCanceledException)
      {
        break;
      }
    }
  }

  private async Task PruneIfDueAsync(IHeartbeatRepository heartbeats, CancellationToken ct)
  {
    DateTimeOffset now = _timeProvider.GetUtcNow();
    if (!_identity.PrunesHeartbeats || (_lastPrune is { } last && now - last < PruneInterval))
    {
      return;
    }

    _lastPrune = now;
    int deleted = await heartbeats.PruneAsync(_options.HeartbeatRetention, ct);
    if (deleted > 0)
    {
      LogPruned(_logger, deleted);
    }
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Heartbeat of {InstanceId} failed; it is tried again at the next interval")]
  private static partial void LogBeatFailed(ILogger logger, Exception exception, string instanceId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't mark {InstanceId} stopped; it will show as silent")]
  private static partial void LogStopMarkFailed(ILogger logger, Exception exception, string instanceId);

  [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} old heartbeats")]
  private static partial void LogPruned(ILogger logger, int count);
}