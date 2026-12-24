namespace Scrinium.Client.Viewing;

/// <summary>The zoom a newly opened document starts at (PREF-1).</summary>
public enum ViewerZoom
{
  /// <summary>The page fills the pane's width (the default).</summary>
  FitWidth,

  /// <summary>The whole page fits in the pane.</summary>
  FitPage,

  /// <summary>100%: the page at its printed size.</summary>
  ActualSize,
}