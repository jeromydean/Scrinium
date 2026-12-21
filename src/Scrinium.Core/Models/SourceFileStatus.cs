namespace Scrinium.Core.Models;

/// <summary>Where processing of a source file stands.</summary>
public enum SourceFileStatus
{
  /// <summary>Stored, but not processed yet: its pages may not be known, and no sheet may point at it.</summary>
  Pending,

  /// <summary>Processed: its pages, renditions, page texts and metadata are stored.</summary>
  Ready,

  /// <summary>Processing gave up on it.</summary>
  Failed,
}