using Microsoft.Extensions.Logging;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Worker.Handlers;

/// <summary>
/// Re-applies an Access tag's grants to the documents carrying it when an admin changes them (POC-5b slice 4), on
/// <c>AccessTagRuleChanged</c>. The work is <see cref="IAccessTagReapplyService"/>'s: it recomputes from the current
/// grants, so a retry or a second quick edit converges. A change to delegation only needs no re-apply: it is
/// acknowledged and stays in the log for the audit.
/// </summary>
public sealed partial class AccessTagReapplyConsumer : IOutboxConsumer
{
  private readonly IAccessTagReapplyService _reapply;
  private readonly ILogger<AccessTagReapplyConsumer> _logger;

  /// <summary>Creates the consumer.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public AccessTagReapplyConsumer(IAccessTagReapplyService reapply, ILogger<AccessTagReapplyConsumer> logger)
  {
    ArgumentNullException.ThrowIfNull(reapply);
    ArgumentNullException.ThrowIfNull(logger);
    _reapply = reapply;
    _logger = logger;
  }

  /// <inheritdoc />
  public string Name => OutboxSubscriptions.AccessTagReapply;

  /// <inheritdoc />
  /// <remarks>Messages are handled one after another, so two edits of one tag apply in order. A failure fails only its own message.</remarks>
  public async Task<IReadOnlyList<DeliveryOutcome>> HandleBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(messages);
    List<DeliveryOutcome> outcomes = new(messages.Count);
    foreach (OutboxMessage message in messages)
    {
      if (message.Type != OutboxMessageTypes.AccessTagRuleChanged)
      {
        outcomes.Add(DeliveryOutcome.Failure(message.Id, $"The Access tag re-apply does not handle message type '{message.Type}'."));
        continue;
      }

      if (!OutboxPayload.TryRead(message.Payload, out AccessTagRuleChange? change) || change is null || change.TagId == Guid.Empty)
      {
        outcomes.Add(DeliveryOutcome.Failure(message.Id, $"Invalid {message.Type} payload."));
        continue;
      }

      if (!change.GrantsChanged)
      {
        outcomes.Add(DeliveryOutcome.Success(message.Id));
        continue;
      }

      try
      {
        int changed = await _reapply.ReapplyAsync(Identity.FromGuid(change.TagId), message.Id, message.ToActor(), ct);
        LogReapplied(_logger, change.TagId, changed);
        outcomes.Add(DeliveryOutcome.Success(message.Id));
      }
      catch (Exception ex) when (!ct.IsCancellationRequested)
      {
        // The dispatcher logs each failed message with its consumer and attempt; the retry starts over and converges.
        outcomes.Add(DeliveryOutcome.Failure(message.Id, ex.Message));
      }
    }

    return outcomes;
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Re-applied Access tag {TagId}: {Changed} documents changed")]
  private static partial void LogReapplied(ILogger logger, Guid tagId, int changed);
}