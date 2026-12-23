namespace Scrinium.Client.Processing;

/// <summary>How a timeline line looks (UI-20).</summary>
public enum TimelineEntryKind
{
  /// <summary>A step that happened (a check mark).</summary>
  Done,

  /// <summary>The step the upload is at.</summary>
  Active,

  /// <summary>A failed attempt that is tried again, or a retry.</summary>
  Retry,

  /// <summary>The failure.</summary>
  Failed,

  /// <summary>A step still to come.</summary>
  Pending,
}