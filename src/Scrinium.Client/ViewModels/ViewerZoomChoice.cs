using Scrinium.Client.Viewing;

namespace Scrinium.Client.ViewModels;

/// <summary>One entry of the Preferences screen's Default zoom box (PREF-1).</summary>
/// <param name="Zoom">The zoom documents opened next start at.</param>
/// <param name="Label">The text shown, e.g. "Fit width".</param>
public sealed record ViewerZoomChoice(ViewerZoom Zoom, string Label)
{
  /// <summary>Returns <see cref="Label"/>, so the box shows the text.</summary>
  public override string ToString() => Label;
}