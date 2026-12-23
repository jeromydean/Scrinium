namespace Scrinium.Core.Uploads;

/// <summary>Where an upload stands at one of its stage chips.</summary>
public enum UploadStageState
{
  /// <summary>Not reached yet.</summary>
  Pending,

  /// <summary>Running now, or waiting to run.</summary>
  Active,

  /// <summary>Finished.</summary>
  Done,

  /// <summary>Processing gave up here.</summary>
  Failed,

  /// <summary>Not run for this upload: the same file was uploaded before, and its processing is reused.</summary>
  Skipped,
}