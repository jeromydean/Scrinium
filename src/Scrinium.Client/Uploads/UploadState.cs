namespace Scrinium.Client.Uploads;

/// <summary>Where one file is in the upload list.</summary>
public enum UploadState
{
  /// <summary>Queued behind other files.</summary>
  Waiting,

  /// <summary>Being sent.</summary>
  Uploading,

  /// <summary>The API accepted it.</summary>
  Done,

  /// <summary>It was refused before sending, or the API answered with an error.</summary>
  Failed,
}