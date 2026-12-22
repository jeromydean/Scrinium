namespace Scrinium.Client.ViewModels;

/// <summary>A quick choice for the upload date, relative to today.</summary>
public enum UploadedPreset
{
  /// <summary>No preset: the hand-entered range (or none) applies.</summary>
  None,

  /// <summary>Uploaded today.</summary>
  Today,

  /// <summary>Uploaded today or in the 6 days before.</summary>
  Last7Days,

  /// <summary>Uploaded today or in the 29 days before.</summary>
  Last30Days,

  /// <summary>Uploaded since the first of January.</summary>
  ThisYear,
}