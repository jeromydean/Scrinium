namespace Scrinium.Client.Health;

/// <summary>Where a problem's or a row's button leads (ADMIN-1).</summary>
public enum HealthNavigation
{
  /// <summary>The Search index page.</summary>
  SearchIndex,

  /// <summary>The Search index page with the rebuild dialog open.</summary>
  StartRebuild,

  /// <summary>The Processing screen's Failed tab.</summary>
  FailedUploads,

  /// <summary>The Processing screen's In progress tab (a stuck job).</summary>
  UploadsInProgress,

  /// <summary>The Services list on the System status page.</summary>
  Services,
}