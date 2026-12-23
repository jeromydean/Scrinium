namespace Scrinium.Client.Api;

/// <summary>What a bulk change did to one document (POC-5).</summary>
public enum BulkOutcome
{
  /// <summary>Something was saved.</summary>
  Changed,

  /// <summary>Nothing needed to change.</summary>
  Unchanged,

  /// <summary>The user may not change the document (see the reason).</summary>
  Forbidden,

  /// <summary>The document is gone or the user can't see it.</summary>
  NotFound,
}