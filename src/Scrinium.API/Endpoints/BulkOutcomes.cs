namespace Scrinium.API.Endpoints;

/// <summary>What a bulk change did to one document (POC-5).</summary>
public static class BulkOutcomes
{
  /// <summary>Something was saved.</summary>
  public const string Changed = "changed";

  /// <summary>Nothing needed to change.</summary>
  public const string Unchanged = "unchanged";

  /// <summary>The caller sees the document but may not make the change (see the reason).</summary>
  public const string Forbidden = "forbidden";

  /// <summary>The document doesn't exist or the caller can't see it (never told apart).</summary>
  public const string NotFound = "notFound";
}