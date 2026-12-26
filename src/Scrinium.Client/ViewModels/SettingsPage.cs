namespace Scrinium.Client.ViewModels;

/// <summary>The Settings area's built pages (ADMIN-1, POC-5); the others are planned parts.</summary>
public enum SettingsPage
{
  /// <summary>System status.</summary>
  SystemStatus,

  /// <summary>Search index.</summary>
  SearchIndex,

  /// <summary>Tags (POC-5).</summary>
  Tags,

  /// <summary>Document types (POC-5).</summary>
  DocumentTypes,

  /// <summary>Access tags (POC-5b).</summary>
  AccessTags,

  /// <summary>Statuses (WORK-1).</summary>
  Statuses,
}