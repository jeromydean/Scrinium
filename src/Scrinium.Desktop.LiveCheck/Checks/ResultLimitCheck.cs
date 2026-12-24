using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-35: a blank search on a stack with more than 10,000 documents says in the header that only the first 10,000 can
/// be browsed, and scrolling to the end shows the strip below the list at exactly 10,000 results. On a smaller stack it
/// checks that both are hidden, and notes that the limit itself wasn't reached.
/// </summary>
public sealed class ResultLimitCheck : ILiveCheck
{
  public string Name => "result-limit";

  public string Description => "over 10,000 matches: the header's hint, and the strip below the list at exactly 10,000 results; hidden for fewer";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    SearchViewModel search = session.ViewModel.Search;
    try
    {
      TextBox searchBox = session.Find<TextBox>("SearchBox");
      session.Click(searchBox);
      searchBox.Clear();
      session.PressKey(Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
      await session.WaitForAsync(() => !search.IsSearching && search.Results.Count > 0, "the results of a blank search", ct);

      TextBlock hint = session.Find<TextBlock>("ResultLimitHintText");
      Border strip = session.Find<Border>("ResultLimitStrip");
      session.Note(string.Format(CultureInfo.InvariantCulture, "{0:N0} documents match.", search.Total));
      LiveSession.Expect(!strip.IsEffectivelyVisible, "The strip is hidden while the list hasn't ended.");
      if (search.Total <= SearchViewModel.MaxResults)
      {
        LiveSession.Expect(!hint.IsEffectivelyVisible, "The hint is hidden when every result can be browsed.");
        session.Note("The limit itself was NOT reached: it needs more than 10,000 documents (docker/README.md \"Sample data\").");
        return;
      }

      LiveSession.Expect(hint.IsEffectivelyVisible && hint.Text == "first 10,000 can be browsed", "The header says that the first 10,000 can be browsed.");
      session.SaveScreenshot("result-limit-hint");

      // The table loads fastest: its rows have no thumbnails.
      session.Click(session.Find<RadioButton>("TableViewButton"));
      await ScrollToTheEndAsync(session, search, ct);

      LiveSession.Expect(search.Results.Count == SearchViewModel.MaxResults, $"The list ends at exactly 10,000 results, not {search.Results.Count}.");
      string expected = string.Format(CultureInfo.InvariantCulture, "Showing the first 10,000 of {0:N0} documents. Narrow your search or change the sort to see others.", search.Total);
      LiveSession.Expect(strip.IsEffectivelyVisible && session.Find<TextBlock>("ResultLimitText").Text == expected, "The strip says: " + expected);

      // At the end of the list nothing more is asked for or added.
      ScrollToEnd(session);
      LiveSession.Expect(!search.IsLoadingMore && search.Results.Count == SearchViewModel.MaxResults, "Scrolling at the end loads nothing more.");
      SaveLightAndDark(session, "result-limit-table");

      session.Click(session.Find<RadioButton>("ListViewButton"));
      LiveSession.Expect(strip.IsEffectivelyVisible, "The strip shows below the list too.");
      session.SaveScreenshot("result-limit-list");
      session.Click(session.Find<RadioButton>("GridViewButton"));
      LiveSession.Expect(strip.IsEffectivelyVisible, "The strip shows below the grid too.");
      session.SaveScreenshot("result-limit-grid");

      await session.SearchForUploadAsync(ct);
      LiveSession.Expect(!strip.IsEffectivelyVisible && !hint.IsEffectivelyVisible, "A narrower search removes the strip and the hint.");
    }
    finally
    {
      // The next checks expect the list, in light.
      search.ResultView = ResultView.List;
      await session.ViewModel.PreferencesService.PendingSave;
      session.Window.RequestedThemeVariant = ThemeVariant.Light;
      Dispatcher.UIThread.RunJobs();
    }
  }

  // Each jump to the end makes the view ask for the next page, as a person's scrolling does.
  private static async Task ScrollToTheEndAsync(LiveSession session, SearchViewModel search, CancellationToken ct)
  {
    while (search.ResultLimitMessage is null)
    {
      int loaded = search.Results.Count;
      ScrollToEnd(session);

      // Yields rather than waiting a fixed step: 199 pages have to load.
      DateTimeOffset deadline = session.UtcNow + LiveSession.DefaultWait;
      while (search.Results.Count == loaded && session.UtcNow < deadline)
      {
        LiveSession.Expect(!search.HasSearchError, $"Loading stopped at {loaded} results: {search.SearchError}");
        Dispatcher.UIThread.RunJobs();
        await Task.Delay(TimeSpan.FromMilliseconds(5), session.Clock, ct);
      }

      LiveSession.Expect(search.Results.Count > loaded, $"No further page loaded after {loaded} results.");
    }

    Dispatcher.UIThread.RunJobs();
  }

  private static void ScrollToEnd(LiveSession session)
  {
    Dispatcher.UIThread.RunJobs();
    ScrollViewer scroll = session.Find<ListBox>("ResultsTable").GetVisualDescendants().OfType<ScrollViewer>().First();
    scroll.Offset = new Vector(0, scroll.Extent.Height - scroll.Viewport.Height);
    Dispatcher.UIThread.RunJobs();
  }

  private static void SaveLightAndDark(LiveSession session, string name)
  {
    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    session.SaveScreenshot(name + "-light");
    session.Window.RequestedThemeVariant = ThemeVariant.Dark;
    session.SaveScreenshot(name + "-dark");
    session.Window.RequestedThemeVariant = ThemeVariant.Light;
  }
}