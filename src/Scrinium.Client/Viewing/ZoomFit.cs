namespace Scrinium.Client.Viewing;

/// <summary>How the page's size is chosen (UI-18).</summary>
public enum ZoomFit
{
  /// <summary>A fixed zoom level (<see cref="ZoomOption.Percent"/>).</summary>
  None,

  /// <summary>The page fills the pane's width.</summary>
  Width,

  /// <summary>The whole page fits in the pane.</summary>
  Page,
}