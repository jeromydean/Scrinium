namespace Scrinium.Core.Uploads;

/// <summary>Which uploads a list shows (the Processing screen's tabs, API-2).</summary>
public enum UploadListFilter
{
  /// <summary>Every upload the caller may see.</summary>
  All,

  /// <summary>Uploads still being processed.</summary>
  InProgress,

  /// <summary>Uploads whose processing gave up.</summary>
  Failed,

  /// <summary>The caller's own uploads.</summary>
  Mine,
}