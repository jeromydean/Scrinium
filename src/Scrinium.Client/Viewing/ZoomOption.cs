using System.Globalization;

namespace Scrinium.Client.Viewing;

/// <summary>
/// One entry of the viewer's zoom box (UI-18): a zoom level from <see cref="MinPercent"/> to
/// <see cref="MaxPercent"/>, Fit width or Fit page. 100% shows the page at its printed size.
/// </summary>
/// <param name="Label">The text in the box, e.g. "125%" or "Fit width".</param>
/// <param name="Fit">How the size is chosen.</param>
/// <param name="Percent">The zoom level; 0 for the fit options.</param>
public sealed record ZoomOption(string Label, ZoomFit Fit, int Percent)
{
  /// <summary>The smallest zoom level.</summary>
  public const int MinPercent = 50;

  /// <summary>The largest zoom level.</summary>
  public const int MaxPercent = 200;

  private static readonly int[] Levels = [50, 75, 100, 125, 150, 200];

  /// <summary>The page fills the pane's width (the default).</summary>
  public static ZoomOption FitWidth { get; } = new("Fit width", ZoomFit.Width, 0);

  /// <summary>The whole page fits in the pane.</summary>
  public static ZoomOption FitPage { get; } = new("Fit page", ZoomFit.Page, 0);

  /// <summary>The zoom levels, smallest first, then Fit width and Fit page.</summary>
  public static IReadOnlyList<ZoomOption> All { get; } =
  [
    .. Levels.Select(p => new ZoomOption(string.Format(CultureInfo.InvariantCulture, "{0}%", p), ZoomFit.None, p)),
    FitWidth,
    FitPage,
  ];

  /// <summary>100%: the page at its printed size (the entry of <see cref="All"/>).</summary>
  public static ZoomOption ActualSize { get; } = All.First(o => o.Fit == ZoomFit.None && o.Percent == 100);

  /// <summary>Returns the entry a document opened next starts at for <paramref name="zoom"/> (PREF-1).</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="zoom"/> isn't a defined value.</exception>
  public static ZoomOption For(ViewerZoom zoom) => zoom switch
  {
    ViewerZoom.FitWidth => FitWidth,
    ViewerZoom.FitPage => FitPage,
    ViewerZoom.ActualSize => ActualSize,
    _ => throw new ArgumentOutOfRangeException(nameof(zoom), zoom, "Unknown viewer zoom."),
  };

  /// <summary>
  /// Returns the next zoom level above <paramref name="shownPercent"/> (the size the page has now,
  /// also under a fit option), or <c>null</c> at <see cref="MaxPercent"/>.
  /// </summary>
  public static ZoomOption? Larger(int shownPercent) =>
    All.FirstOrDefault(o => o.Fit == ZoomFit.None && o.Percent > shownPercent);

  /// <summary>Returns the next zoom level below <paramref name="shownPercent"/>, or <c>null</c> at <see cref="MinPercent"/>.</summary>
  public static ZoomOption? Smaller(int shownPercent) =>
    All.LastOrDefault(o => o.Fit == ZoomFit.None && o.Percent < shownPercent);
}