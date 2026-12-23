namespace Scrinium.Client.Processing;

/// <summary>One line of the selected upload's timeline (UI-20).</summary>
/// <param name="Text">"Split: 38 pages".</param>
/// <param name="Time">"14:06:09"; <c>null</c> for a step still to come.</param>
/// <param name="Kind">How the line looks.</param>
public sealed record TimelineEntry(string Text, string? Time, TimelineEntryKind Kind)
{
  /// <summary><c>true</c> for <see cref="TimelineEntryKind.Done"/>.</summary>
  public bool IsDone => Kind == TimelineEntryKind.Done;

  /// <summary><c>true</c> for <see cref="TimelineEntryKind.Active"/>.</summary>
  public bool IsActive => Kind == TimelineEntryKind.Active;

  /// <summary><c>true</c> for <see cref="TimelineEntryKind.Retry"/>.</summary>
  public bool IsRetry => Kind == TimelineEntryKind.Retry;

  /// <summary><c>true</c> for <see cref="TimelineEntryKind.Failed"/>.</summary>
  public bool IsFailed => Kind == TimelineEntryKind.Failed;

  /// <summary><c>true</c> for <see cref="TimelineEntryKind.Pending"/>.</summary>
  public bool IsPending => Kind == TimelineEntryKind.Pending;
}