using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-27: measures the search screen's results column with the window at its minimum width (1100 px). The
/// uploads pane that squeezed it went with UI-20; the filter panel and the preview together still leave it
/// under 480 px there, so the preview gives way while the filter panel is docked (UI-38: as a flyout it takes no room).
/// </summary>
public static class ResultsColumn
{
  /// <summary>The narrowest the results column may be.</summary>
  public const double MinWidth = 480;

  /// <summary>The window width it is measured at (the window's minimum).</summary>
  public const double WindowWidth = 1100;

  /// <summary>
  /// At <see cref="WindowWidth"/> with the filter panel docked, checks that the preview gives way and the results
  /// column keeps at least <see cref="MinWidth"/>; with the filter panel closed, that the preview of the selected
  /// result opens and the column still keeps it. Saves <paramref name="screenshot"/> (filters open) and
  /// <paramref name="screenshot"/>-preview. Puts the window's width and the filter panel back. A result must be selected.
  /// </summary>
  /// <returns>The results column's width with the filter panel open.</returns>
  public static async Task<double> CheckAsync(LiveSession session, string screenshot, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    double width = session.Window.Width;
    SidePanelState filters = session.ViewModel.Search.Filters.Panel;
    bool pinned = filters.IsPinned;
    try
    {
      session.PinFilters();
      session.Window.Width = WindowWidth;
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(session.Find<Control>("FilterPanelArea").IsEffectivelyVisible, "The filter panel is docked.");
      LiveSession.Expect(!session.ViewModel.Search.Preview.IsOpen, "With the filter panel open at the minimum width, the preview gives way.");
      double withFilters = Measure(session, "filter panel open, preview closed");
      session.SaveScreenshot(screenshot);

      session.Click(session.Find<Control>("FiltersButton"));
      await session.WaitForAsync(() => session.ViewModel.Search.Preview is { IsOpen: true, IsLoading: false }, "the preview to open once the filter panel closes", ct);
      LiveSession.Expect(session.Find<Border>("PreviewPanel").IsEffectivelyVisible, "The preview is shown.");
      Measure(session, "filter panel closed, preview open");
      session.SaveScreenshot(screenshot + "-preview");
      return withFilters;
    }
    finally
    {
      filters.Restore(pinned);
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