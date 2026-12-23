namespace Scrinium.Core.Constants;

/// <summary>Outbox message types. Producers and worker handlers must use these constants.</summary>
public static class OutboxMessageTypes
{
  /// <summary>
  /// A sheet was created or changed (moved within or between bundles) and must be (re)indexed. The
  /// payload is <see cref="Outbox.OutboxPayload.ForSheet"/>.
  /// </summary>
  public const string SheetIndexed = "SheetIndexed";

  /// <summary>A sheet was deleted and must be removed from the index. The payload is <see cref="Outbox.OutboxPayload.ForSheet"/>.</summary>
  public const string SheetRemoved = "SheetRemoved";

  /// <summary>
  /// A bundle was created, changed (its ACL) or deleted, and its bundle document must be (re)indexed or
  /// removed. The payload is <see cref="Outbox.OutboxPayload.ForEntity"/> with the bundle id.
  /// </summary>
  public const string BundleIndexed = "BundleIndexed";

  /// <summary>
  /// A role mapping was added or removed by an admin (POC-3 slice 2). Nothing consumes it yet: it is the
  /// record AUDIT-1 will read. The payload is <see cref="Outbox.OutboxPayload.ForEntity"/> with the mapping id.
  /// </summary>
  public const string RoleMappingChanged = "RoleMappingChanged";

  /// <summary>
  /// A person changed a bundle's ACL (POC-3 slice 3). Nothing consumes it yet: it is the record AUDIT-1 will
  /// read (the index follows the <see cref="BundleIndexed"/> sent with it). The payload is
  /// <see cref="Outbox.OutboxPayload.ForEntity"/> with the bundle id.
  /// </summary>
  public const string BundleAccessChanged = "BundleAccessChanged";

  /// <summary>
  /// An admin asked for a search index rebuild (ADMIN-1). Kept for the log (AUDIT-1 adds a reader). The payload is
  /// <see cref="Outbox.OutboxPayload.ForEntity"/> with the rebuild id.
  /// </summary>
  public const string SearchIndexRebuildRequested = "SearchIndexRebuildRequested";

  /// <summary>An admin cancelled a search index rebuild (ADMIN-1). The payload is <see cref="Outbox.OutboxPayload.ForEntity"/> with the rebuild id.</summary>
  public const string SearchIndexRebuildCancelled = "SearchIndexRebuildCancelled";

  /// <summary>
  /// A search index rebuild ended: done, failed or cancelled (ADMIN-1), written by the Worker that ran it. The
  /// payload is <see cref="Outbox.OutboxPayload.For{T}"/> with the rebuild id and its outcome.
  /// </summary>
  public const string SearchIndexRebuildFinished = "SearchIndexRebuildFinished";

  /// <summary>
  /// An admin changed the live search index's replicas or refresh interval (ADMIN-1). The payload is
  /// <see cref="Outbox.OutboxPayload.For{T}"/> with the old and new values.
  /// </summary>
  public const string SearchIndexSettingsChanged = "SearchIndexSettingsChanged";

  /// <summary>
  /// An admin retried dead outbox deliveries (ADMIN-1). Kept for the log (AUDIT-1 adds a reader). The payload is
  /// <see cref="Outbox.OutboxPayload.For{T}"/> with a <see cref="Outbox.DeadLettersRetried"/>.
  /// </summary>
  public const string OutboxDeliveriesRetried = "OutboxDeliveriesRetried";
}