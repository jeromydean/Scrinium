using Scrinium.Client.Api;

namespace Scrinium.Client.Processing;

/// <summary>Builds the selected upload's timeline lines (UI-20). Pure.</summary>
public static class UploadTimeline
{
  /// <summary>
  /// The events in order, then, while the upload is processed, the step it is at (with its pages), then
  /// the stages still to come (Indexed as "Searchable").
  /// </summary>
  public static IReadOnlyList<TimelineEntry> For(UploadDetails details, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(details);
    ArgumentNullException.ThrowIfNull(zone);
    List<TimelineEntry> entries = details.Events
      .OrderBy(e => e.At)
      .Select(e => new TimelineEntry(UploadText.Event(e), UploadText.Time(e.At, zone), KindOf(e)))
      .ToList();

    UploadEntry upload = details.Upload;
    if (upload.State == UploadEntry.ProcessingState)
    {
      entries.Add(new TimelineEntry(UploadText.Progress(upload) ?? UploadText.Step(upload.Stage), null, TimelineEntryKind.Active));
    }

    if (upload.State != UploadEntry.FailedState)
    {
      foreach (UploadStage stage in upload.Stages.Where(s => s.State == "pending"))
      {
        entries.Add(new TimelineEntry(stage.Name == "Indexed" ? UploadText.Searchable : stage.Name, null, TimelineEntryKind.Pending));
      }
    }

    return entries;
  }

  private static TimelineEntryKind KindOf(UploadEvent uploadEvent) => uploadEvent.Kind switch
  {
    UploadEvent.FailedKind => TimelineEntryKind.Failed,
    UploadEvent.RetryScheduledKind or UploadEvent.RestartedKind => TimelineEntryKind.Retry,
    _ => TimelineEntryKind.Done,
  };
}