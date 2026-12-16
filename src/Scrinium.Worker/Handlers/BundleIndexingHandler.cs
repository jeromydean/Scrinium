using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Worker.Handlers;

/// <summary>Indexes a bundle (with its ACL tokens) in the search projection.</summary>
public sealed partial class BundleIndexingHandler(
  IBundleRepository bundleRepository,
  ISearchService searchService,
  ILogger<BundleIndexingHandler> logger) : IOutboxMessageHandler
{
  public string MessageType => OutboxMessageTypes.BundleIndexed;

  public async Task HandleAsync(string payload, CancellationToken ct)
  {
    if (!OutboxPayload.TryReadEntityId(payload, out Identity? bundleId) || bundleId is null)
    {
      throw new FormatException($"Invalid {MessageType} payload.");
    }

    Bundle? bundle = await bundleRepository.GetByIdAsync(bundleId, ct);
    if (bundle == null)
    {
      LogBundleNotFound(logger, bundleId.Value);
      return;
    }

    await searchService.IndexBundleAsync(bundle, ct);
    LogBundleIndexed(logger, bundleId.Value);
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Bundle {Id} not found for indexing")]
  private static partial void LogBundleNotFound(ILogger logger, Guid id);

  [LoggerMessage(Level = LogLevel.Information, Message = "Indexed bundle {Id}")]
  private static partial void LogBundleIndexed(ILogger logger, Guid id);
}