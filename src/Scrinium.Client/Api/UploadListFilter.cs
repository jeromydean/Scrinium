namespace Scrinium.Client.Api;

/// <summary>Which uploads the Processing screen lists (its tabs, UI-20).</summary>
public enum UploadListFilter
{
  /// <summary>Every upload the user may see.</summary>
  All,

  /// <summary>Uploads still being processed.</summary>
  InProgress,

  /// <summary>Uploads that failed.</summary>
  Failed,

  /// <summary>The user's own uploads.</summary>
  Mine,
}