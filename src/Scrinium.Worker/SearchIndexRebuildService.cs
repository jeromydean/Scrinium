using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;
using Scrinium.Infrastructure.Outbox;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Worker;

/// <summary>
/// Claims requested or abandoned search index rebuilds (ADMIN-1) and runs them with
/// <see cref="SearchIndexRebuildRunner"/>. It runs beside the outbox loop, so the indexer keeps writing to both
/// indexes while the backfill runs, and it runs even while the live mapping is out of date.
/// </summary>
public sealed partial class SearchIndexRebuildService : BackgroundService
{
  /// <summary>How often it looks for a rebuild to claim.</summary>
  public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

  private readonly IServiceScopeFactory _scopeFactory;
  private readonly OutboxWorkerId _workerId;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<SearchIndexRebuildService> _logger;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchIndexRebuildService(IServiceScopeFactory scopeFactory, OutboxWorkerId workerId, TimeProvider timeProvider, ILogger<SearchIndexRebuildService> logger)
  {
    ArgumentNullException.ThrowIfNull(scopeFactory);
    ArgumentNullException.ThrowIfNull(workerId);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);
    _scopeFactory = scopeFactory;
    _workerId = workerId;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  /// <summary>Claims and runs at most one rebuild. Returns <c>true</c> when it ran one.</summary>
  public async Task<bool> RunOnceAsync(CancellationToken ct)
  {
    using (IServiceScope scope = _scopeFactory.CreateScope())
    {
      ISearchIndexRebuildRepository rebuilds = scope.ServiceProvider.GetRequiredService<ISearchIndexRebuildRepository>();
      SearchIndexRebuild? claimed = await rebuilds.ClaimAsync(_workerId.Value, SearchIndexRebuildRunner.Lease, ct);
      if (claimed is null)
      {
        return false;
      }

      LogClaimed(_logger, claimed.Id.Value, claimed.State);
      await scope.ServiceProvider.GetRequiredService<SearchIndexRebuildRunner>().RunAsync(claimed, _workerId.Value, ct);
      return true;
    }
  }

  /// <inheritdoc />
  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    while (!stoppingToken.IsCancellationRequested)
    {
      try
      {
        await RunOnceAsync(stoppingToken);
        await Task.Delay(PollInterval, _timeProvider, stoppingToken);
      }
      catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
      {
        break;
      }
      catch (Exception ex)
      {
        LogFailed(_logger, ex);
        try
        {
          await Task.Delay(PollInterval, _timeProvider, stoppingToken);
        }
        catch (OperationCanceledException)
        {
          break;
        }
      }
    }
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Claimed search index rebuild {Id} ({State})")]
  private static partial void LogClaimed(ILogger logger, Guid id, SearchIndexRebuildState state);

  [LoggerMessage(Level = LogLevel.Error, Message = "Looking for a search index rebuild failed; trying again shortly")]
  private static partial void LogFailed(ILogger logger, Exception exception);
}