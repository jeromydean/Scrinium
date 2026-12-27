using System.Collections.Frozen;
using Scrinium.Core.Constants;

namespace Scrinium.Core.Outbox;

/// <summary>
/// Which consumers receive each outbox message type. <see cref="Models.OutboxMessage"/> creates one
/// delivery per consumer listed here. Adding a consumer means adding it to <see cref="Default"/>;
/// events written before that are not replayed to it.
/// </summary>
public sealed class OutboxSubscriptions
{
  /// <summary>The consumer that keeps the search index in step with the sheets and bundles.</summary>
  public const string SearchIndexer = "search-indexer";

  /// <summary>The consumer that re-applies an Access tag's grants to the documents carrying it (POC-5b).</summary>
  public const string AccessTagReapply = "access-tag-reapply";

  /// <summary>The subscriptions the application runs with.</summary>
  public static OutboxSubscriptions Default { get; } = new(new Dictionary<string, IReadOnlyList<string>>
  {
    [OutboxMessageTypes.SheetIndexed] = [SearchIndexer],
    [OutboxMessageTypes.SheetRemoved] = [SearchIndexer],
    [OutboxMessageTypes.BundleIndexed] = [SearchIndexer],
    [OutboxMessageTypes.RoleMappingChanged] = [],
    [OutboxMessageTypes.BundleAccessChanged] = [],
    [OutboxMessageTypes.SearchIndexRebuildRequested] = [],
    [OutboxMessageTypes.SearchIndexRebuildCancelled] = [],
    [OutboxMessageTypes.SearchIndexRebuildFinished] = [],
    [OutboxMessageTypes.SearchIndexSettingsChanged] = [],
    [OutboxMessageTypes.OutboxDeliveriesRetried] = [],
    [OutboxMessageTypes.ServiceInstancesRemoved] = [],
    [OutboxMessageTypes.TagDefinitionChanged] = [],
    [OutboxMessageTypes.DocumentTypeDefinitionChanged] = [],
    [OutboxMessageTypes.StatusDefinitionChanged] = [],
    [OutboxMessageTypes.BundlePropertiesChanged] = [],
    [OutboxMessageTypes.BundleTagged] = [],
    [OutboxMessageTypes.BundleUntagged] = [],
    [OutboxMessageTypes.AccessTagRuleChanged] = [AccessTagReapply],
  });

  private readonly FrozenDictionary<string, IReadOnlyList<string>> _consumersByType;

  /// <summary>Creates subscriptions from a map of message type to consumer names.</summary>
  /// <param name="consumersByType">A type may map to an empty list: the event is kept only for the log.</param>
  public OutboxSubscriptions(IReadOnlyDictionary<string, IReadOnlyList<string>> consumersByType)
  {
    ArgumentNullException.ThrowIfNull(consumersByType);
    _consumersByType = consumersByType.ToFrozenDictionary(StringComparer.Ordinal);
  }

  /// <summary>Every consumer that receives at least one message type, in name order.</summary>
  public IReadOnlyList<string> Consumers => _consumersByType.Values.SelectMany(c => c).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

  /// <summary>Returns the consumers subscribed to a message type.</summary>
  /// <exception cref="ArgumentException">The type is not mapped, so an event of it would never be read.</exception>
  public IReadOnlyList<string> ConsumersOf(string messageType)
  {
    ArgumentNullException.ThrowIfNull(messageType);
    if (!_consumersByType.TryGetValue(messageType, out IReadOnlyList<string>? consumers))
    {
      throw new ArgumentException($"Outbox message type '{messageType}' has no subscription entry.", nameof(messageType));
    }

    return consumers;
  }
}