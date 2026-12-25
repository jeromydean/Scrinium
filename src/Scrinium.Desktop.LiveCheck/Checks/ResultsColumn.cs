using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-27: measures the search screen's results column with the window at its minimum width (1100 px) and the preview
/// open beside it. The filters lie over both and take no room (UI-44).
/// </summary>
public static class ResultsColumn
{
  /// <summary>The narrowest the results column may be.</summary>
  public const double MinWidth = 480;

  /// <summary>The window width it is measured at (the window's minimum).</summary>
  public const double WindowWidth = 1100;

  /// <summary>
  /// At <see cref="WindowWidth"/>, checks that the preview of the selected result is open and the results column keeps at
  /// least <see cref="MinWidth"/>, and that opening the filters changes neither. Saves <paramref name="screenshot"/>
  /// (filters open) and <paramref name="screenshot"/>-preview. Puts the window's width back. A result must be selected.
  /// </summary>
  /// <returns>The results column's width.</returns>
  public static async Task<double> CheckAsync(LiveSession session, string screenshot, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    double width = session.Window.Width;
    try
    {
      session.Window.Width = WindowWidth;
      Dispatcher.UIThread.RunJobs();
      await session.WaitForAsync(() => session.ViewModel.Search.Preview is { IsOpen: true, IsLoading: false }, "the preview at the minimum width", ct);
      LiveSession.Expect(session.Find<Border>("PreviewPanel").IsEffectivelyVisible, "The preview is shown.");
      double column = Measure(session, "preview open");
      session.SaveScreenshot(screenshot + "-preview");

      session.OpenFilters();
      LiveSession.Expect(session.Find<Control>("FilterPanelArea").IsEffectivelyVisible, "The filters are open.");
      LiveSession.Expect(Math.Abs(Measure(session, "preview and filters open") - column) < 0.5, "The filters leave the results column's width alone.");
      LiveSession.Expect(session.ViewModel.Search.Preview.IsOpen, "The preview stays open under the filters.");
      session.SaveScreenshot(screenshot);
      return column;
    }
    finally
    {
      session.CloseFilters();
      session.Window.Width = width;
      Dispatcher.UIThread.RunJobs();
    }
  }

  private static double Measure(LiveSession session, string layout)
  {
    Dispatcher.UIThread.RunJobs();
    double results = session.Find<Control>("ResultsCard").Bounds.Width;
    session.Note(string.Format(CultureInfo.InvariantCulture, "Results column at {0} px, {1}: {2:0} px", WindowWidth, layout, results));
    LiveSession.Expect(
      results >= MinWidth,
      string.Format(CultureInfo.InvariantCulture, "The results column is at least {0} px wide at {1} px, {2} (it is {3:0} px).", MinWidth, WindowWidth, layout, results));
    return results;
  }
}