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
}