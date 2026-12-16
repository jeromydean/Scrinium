namespace Scrinium.Core.Constants;

/// <summary>Outbox message types. Producers and worker handlers must use these constants.</summary>
public static class OutboxMessageTypes
{
  /// <summary>A bundle was created or changed and must be (re)indexed.</summary>
  public const string BundleIndexed = "BundleIndexed";

  /// <summary>A sheet was created or changed and must be (re)indexed.</summary>
  public const string SheetIndexed = "SheetIndexed";

  /// <summary>A sheet was deleted and must be removed from the index.</summary>
  public const string SheetRemoved = "SheetRemoved";
}