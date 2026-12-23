namespace Scrinium.Core.Models;

/// <summary>What happened to an upload, as recorded in its timeline (<see cref="IngestionJobEvent"/>). Stored as its name.</summary>
public enum IngestionJobEventKind
{
  /// <summary>The upload arrived and its file was stored.</summary>
  Received,

  /// <summary>A stage finished; <see cref="IngestionJobEvent.Stage"/> names it.</summary>
  StageFinished,

  /// <summary>An attempt at a stage failed and the stage is tried again later.</summary>
  RetryScheduled,

  /// <summary>Processing gave up at a stage.</summary>
  Failed,

  /// <summary>The uploader retried a failed upload: it starts again.</summary>
  Restarted,

  /// <summary>
  /// The processing worker working on it stopped answering (its lease ran out) and another claim took the job
  /// over (ADMIN-1); counted to find stuck uploads.
  /// </summary>
  LeaseLost,
}