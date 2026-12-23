using Microsoft.Extensions.Logging;
using Scrinium.Core.Interfaces;

namespace Scrinium.Infrastructure.Search;

/// <summary>
/// Rebuilds the search index from PostgreSQL: empties the index and brings its schema up to date, then
/// queues every sheet for indexing through the outbox. Run it with the normal Worker stopped; starting
/// the Worker afterwards indexes the queued bundles and sheets.
/// </summary>
public sealed partial class SearchIndexRebuilder
{
  /// <summary>Outbox messages saved per transaction.</summary>
  public const int BatchSize = 1000;

  private readonly ISearchSchemaInitializer _schema;
  private readonly IOutboxRepository _outbox;
  private readonly IRequestOrigin _origin;
  private readonly ILogger<SearchIndexRebuilder> _logger;

  public SearchIndexRebuilder(ISearchSchemaInitializer schema, IOutboxRepository outbox, IRequestOrigin origin, ILogger<SearchIndexRebuilder> logger)
  {
    ArgumentNullException.ThrowIfNull(schema);
    ArgumentNullException.ThrowIfNull(outbox);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(logger);
    _schema = schema;
    _outbox = outbox;
    _origin = origin;
    _logger = logger;
  }

  /// <summary>Empties and resets the index, then queues every bundle and sheet. Nothing is queued when the reset fails.</summary>
  /// <param name="ct">Cancels the rebuild.</param>
  /// <returns>The number of bundles and sheets queued.</returns>
  public async Task<int> RebuildAsync(CancellationToken ct = default)
  {
    LogResetting(_logger);
    await _schema.ResetAsync(ct);

    int queued = await _outbox.AddIndexMessagesForAllAsync(BatchSize, await _origin.GetActorAsync(ct), ct);
    LogQueued(_logger, queued);
    return queued;
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Emptying the search index and resetting its schema.")]
  private static partial void LogResetting(ILogger logger);

  [LoggerMessage(Level = LogLevel.Information, Message = "Queued {Count} bundles and sheets for indexing.")]
  private static partial void LogQueued(ILogger logger, int count);
}