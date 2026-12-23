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
}