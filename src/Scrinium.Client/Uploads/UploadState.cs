namespace Scrinium.Client.Uploads;

/// <summary>Where one file is in the upload list.</summary>
public enum UploadState
{
  /// <summary>Queued behind other files.</summary>
  Waiting,

  /// <summary>Being sent.</summary>
  Uploading,

  /// <summary>The API accepted it and is making its sheets.</summary>
  Processing,

  /// <summary>The API accepted it and its sheets are in the bundle.</summary>
  Done,

  /// <summary>It was refused before sending, the API answered with an error, or processing failed.</summary>
  Failed,
}