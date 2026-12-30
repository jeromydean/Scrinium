namespace Scrinium.Client.Viewing;

/// <summary>
/// How the viewer shows the current page (UI-18): its size, its rotation, the words find marks on it
/// and whether recognized words are tinted (VIEW-2). Sent to the page viewer with every page, so
/// flipping pages keeps it. It only changes the view, never the stored page.
/// </summary>
/// <param name="Fit">How the size is chosen.</param>
/// <param name="Percent">The zoom level when <paramref name="Fit"/> is <see cref="ZoomFit.None"/>.</param>
/// <param name="Rotation">The extra turn clockwise in degrees: 0, 90, 180 or 270.</param>
/// <param name="Marks">The words and phrases to mark on the sheet (see <see cref="FindTerms"/>).</param>
/// <param name="ShowOcrText">Whether recognized words are tinted.</param>
public sealed record PageViewState(ZoomFit Fit, int Percent, int Rotation, IReadOnlyList<string> Marks, bool ShowOcrText)
{
  /// <summary>Fit width, upright, nothing marked or tinted.</summary>
  public static PageViewState Default { get; } = new(ZoomFit.Width, 100, 0, [], false);
}