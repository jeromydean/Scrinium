using Microsoft.Extensions.Logging;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search;

/// <summary>
/// The <c>rebuild-search-index</c> command (ADMIN-1): asks for a rebuild with the live index's settings (or joins
/// the one already active) and runs it in this process with <see cref="SearchIndexRebuildRunner"/>. A running Worker
/// may hold it instead (the lease keeps them apart); then this follows its progress until it ends.
/// </summary>
public sealed partial class SearchIndexRebuilder
{
  /// <summary>How often a rebuild held by another process is checked.</summary>
  public static readonly TimeSpan FollowInterval = TimeSpan.FromSeconds(2);

  private readonly SearchIndexRebuildRequester _requester;
  private readonly ISearchIndexRebuildRepository _rebuilds;
  private readonly SearchIndexRebuildRunner _runner;
  private readonly TimeProvider _timeProvider;
  private readonly ILogger<SearchIndexRebuilder> _logger;

  /// <summary>Creates the command.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public SearchIndexRebuilder(
    SearchIndexRebuildRequester requester,
    ISearchIndexRebuildRepository rebuilds,
    SearchIndexRebuildRunner runner,
    TimeProvider timeProvider,
    ILogger<SearchIndexRebuilder> logger)
  {
    ArgumentNullException.ThrowIfNull(requester);
    ArgumentNullException.ThrowIfNull(rebuilds);
    ArgumentNullException.ThrowIfNull(runner);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(logger);
    _requester = requester;
    _rebuilds = rebuilds;
    _runner = runner;
    _timeProvider = timeProvider;
    _logger = logger;
  }

  /// <summary>Requests (or joins) a rebuild and runs or follows it to its end.</summary>
  /// <param name="worker">This process's lease owner.</param>
  /// <param name="ct">Stops the command; a rebuild it was running is left for the next claimer.</param>
  /// <returns>How the rebuild ended.</returns>
  /// <exception cref="ArgumentException"><paramref name="worker"/> is blank.</exception>
  public async Task<SearchIndexRebuild> RebuildAsync(string worker, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SearchIndexRebuild? rebuild = await _requester.RequestAsync(null, null, ct);
    if (rebuild is null)
    {
      rebuild = await _rebuilds.GetActiveAsync(ct);
      if (rebuild is null)
      {
        // The active one ended between the two reads: ask again.
        rebuild = await _requester.RequestAsync(null, null, ct)
          ?? throw new InvalidOperationException("Another rebuild started at the same time; run the command again.");
      }
      else
      {
        LogJoined(_logger, rebuild.Id.Value);
      }
    }

    while (true)
    {
      SearchIndexRebuild? claimed = await _rebuilds.ClaimAsync(worker, SearchIndexRebuildRunner.Lease, ct);
      if (claimed is not null && claimed.Id == rebuild.Id)
      {
        await _runner.RunAsync(claimed, worker, ct);
      }
      else
      {
        await Task.Delay(FollowInterval, _timeProvider, ct);
      }

      SearchIndexRebuild current = await _rebuilds.GetAsync(rebuild.Id, ct)
        ?? throw new InvalidOperationException("Rebuild " + rebuild.Id.Value + " disappeared.");
      if (!current.IsActive)
      {
        return current;
      }

      LogProgress(_logger, current.State, current.Done, current.Total);
    }
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "A rebuild ({Id}) was already active; this command joins it")]
  private static partial void LogJoined(ILogger logger, Guid id);

  [LoggerMessage(Level = LogLevel.Information, Message = "Rebuild {State}: {Done} of {Total} sheets copied")]
  private static partial void LogProgress(ILogger logger, SearchIndexRebuildState state, long done, long total);
}