namespace Scrinium.Core.Metadata;

/// <summary>What happened to a list entry, as its definition event records it (POC-5).</summary>
public enum ListChangeAction
{
  /// <summary>Created.</summary>
  Created,

  /// <summary>Name, colour or description changed.</summary>
  Changed,

  /// <summary>Archived.</summary>
  Archived,

  /// <summary>Restored from the archive.</summary>
  Restored,

  /// <summary>Deleted (only possible while unused).</summary>
  Deleted,
}