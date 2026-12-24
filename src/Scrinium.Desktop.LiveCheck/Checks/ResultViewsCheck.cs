using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-30: the results as a table sorted by the server, and as a grid of thumbnails; the view chosen is saved on the
/// machine. Uploads four documents whose file names (their titles) sort differently with and without case and accent
/// folding, sorts the table by Title both ways, switches to the grid, then opens a second window on the same
/// preferences file (the run's own, under the temp folder) and checks that it opens in the grid.
/// </summary>
public sealed class ResultViewsCheck : ILiveCheck
{
  /// <summary>
  /// The titles' first words. Folded, A to Z, they are in this order; a plain ordinal sort would give Banana, apple,
  /// fig, Éclair.
  /// </summary>
  public static readonly IReadOnlyList<string> TitleWords = ["apple", "Banana", "Éclair", "fig"];

  public string Name => "result-views";

  public string Description => "the table sorts by Title on the server both ways, the grid shows thumbnails, a new window opens in the saved view";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    Func<string, ServiceProvider> newClient = session.NewClientServices
      ?? throw new LiveCheckFailedException("The session can't open a second window.");
    SearchViewModel search = session.ViewModel.Search;
    try
    {
      List<string> runIds = [];
      string runBase = "rv" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..12];
      for (int i = 0; i < TitleWords.Count; i++)
      {
        string runId = runBase + (char)('a' + i);
        string fileName = TitleWords[i] + " " + runId + ".pdf";
        await LiveUpload.CreateAsync(session.ApiClient, runId, fileName, LiveUpload.SyntheticPdf(runId), "application/pdf", session.Clock, ct);
        runIds.Add(runId);
      }

      LiveSession.Expect(!search.Filters.Panel.IsOpen, "The filter panel is closed at the start (UI-38).");
      TextBox searchBox = session.Find<TextBox>("SearchBox");
      session.Click(searchBox);
      searchBox.Clear();
      session.TypeText(string.Join(" OR ", runIds));
      session.PressKey(Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
      await session.WaitForAsync(() => !search.IsSearching && search.Results.Count == TitleWords.Count, "the four uploads in one result set", ct);

      session.Click(session.Find<RadioButton>("TableViewButton"));
      LiveSession.Expect(session.Find<ListBox>("ResultsTable").IsEffectivelyVisible, "The table shows after a click on Table.");

      Button title = session.Find<Button>("SortByTitleHeader");
      session.Click(title);
      await session.WaitForAsync(() => !search.IsSearching && search.CurrentSort == SearchSort.TitleAscending && search.Results.Count == TitleWords.Count, "the results sorted by Title, A to Z", ct);
      List<string> ascending = VisibleTitles(session);
      session.Note("A to Z: " + string.Join(", ", ascending));
      LiveSession.Expect(ascending.Count == TitleWords.Count, "The table shows a row for each upload.");
      LiveSession.Expect(StartsInOrder(ascending, TitleWords), "Title A to Z puts apple, Banana, Éclair, fig in that order (case and accents ignored).");
      LiveSession.Expect(IsSorted(ascending, descending: false), "The visible titles are A to Z, case and accents ignored.");

      session.Click(title);
      await session.WaitForAsync(() => !search.IsSearching && search.CurrentSort == SearchSort.TitleDescending && search.Results.Count == TitleWords.Count, "the results sorted by Title, Z to A", ct);
      List<string> descending = VisibleTitles(session);
      session.Note("Z to A: " + string.Join(", ", descending));
      LiveSession.Expect(descending.SequenceEqual(ascending.AsEnumerable().Reverse()), "A second click on Title reverses the order.");

      // The preview open beside the table, as in the screenshots of the unit tests.
      session.Click(Cell(session, "ResultsTable", 0, "TableTitle"));
      await session.WaitForAsync(() => search.Preview.IsOpen && !search.Preview.IsLoading, "the preview of the first row", ct);
      SaveLightAndDark(session, "result-views-table");

      session.Click(session.Find<RadioButton>("GridViewButton"));
      LiveSession.Expect(session.Find<ListBox>("ResultsGrid").IsEffectivelyVisible, "The grid shows after a click on Grid.");
      await session.WaitForAsync(() => search.Results.All(r => r.Image is not null), "every tile's thumbnail", ct);
      SaveLightAndDark(session, "result-views-grid");

      await session.ViewModel.PreferencesService.PendingSave;

      await ExpectNewWindowOpensInGridAsync(session, newClient, ct);
    }
    finally
    {
      // The next checks expect the list.
      search.ResultView = ResultView.List;
      await session.ViewModel.PreferencesService.PendingSave;

      session.Window.RequestedThemeVariant = ThemeVariant.Light;
      Dispatcher.UIThread.RunJobs();
    }
  }

  /// <summary>
  /// Returns the text compared when checking an order: accents removed and lower case, as the index's sort
  /// normalizer does (lowercase, then ASCII folding).
  /// </summary>
  public static string FoldForSort(string text)
  {
    ArgumentNullException.ThrowIfNull(text);
    StringBuilder folded = new(text.Length);
    foreach (char c in text.Normalize(NormalizationForm.FormD))
    {
      if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
      {
        folded.Append(char.ToLowerInvariant(c));
      }
    }

    return folded.ToString().Normalize(NormalizationForm.FormC);
  }

  /// <summary>Returns whether the titles are in order (each folded title ordinal-compared with the next).</summary>
  public static bool IsSorted(IReadOnlyList<string> titles, bool descending)
  {
    ArgumentNullException.ThrowIfNull(titles);
    for (int i = 1; i < titles.Count; i++)
    {
      int compared = string.CompareOrdinal(FoldForSort(titles[i - 1]), FoldForSort(titles[i]));
      if (descending ? compared < 0 : compared > 0)
      {
        return false;
      }
    }

    return true;
  }

  /// <summary>Returns whether the i-th title starts with the i-th word, for every word, and there are as many titles.</summary>
  public static bool StartsInOrder(IReadOnlyList<string> titles, IReadOnlyList<string> words)
  {
    ArgumentNullException.ThrowIfNull(titles);
    ArgumentNullException.ThrowIfNull(words);
    return titles.Count == words.Count
      && titles.Zip(words).All(pair => pair.First.StartsWith(pair.Second + " ", StringComparison.Ordinal));
  }

  // The titles the table's rows show, top to bottom.
  private static List<string> VisibleTitles(LiveSession session)
  {
    ListBox table = session.Find<ListBox>("ResultsTable");
    Dispatcher.UIThread.RunJobs();
    List<string> titles = [];
    for (int i = 0; i < table.ItemCount; i++)
    {
      titles.Add(((TextBlock)Cell(session, "ResultsTable", i, "TableTitle")).Text ?? string.Empty);
    }

    return titles;
  }

  private static Control Cell(LiveSession session, string listName, int index, string cellName)
  {
    ListBox list = session.Find<ListBox>(listName);
    list.ScrollIntoView(index);
    Dispatcher.UIThread.RunJobs();
    Control row = list.ContainerFromIndex(index) ?? throw new LiveCheckFailedException($"Row {index + 1} of {listName} is not shown.");
    return row.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == cellName)
      ?? throw new LiveCheckFailedException($"Row {index + 1} of {listName} has no {cellName}.");
  }

  private static void SaveLightAndDark(LiveSession session, string name)
  {
    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    Dispatcher.UIThread.RunJobs();
    session.SaveScreenshot(name + "-light");
    session.Window.RequestedThemeVariant = ThemeVariant.Dark;
    Dispatcher.UIThread.RunJobs();
    session.SaveScreenshot(name + "-dark");
    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    Dispatcher.UIThread.RunJobs();
  }

  // A new window, with a client of its own on the run's preferences file, opens in the grid the first one saved.
  // The first window stays open: the checks after this one use it.
  private static async Task ExpectNewWindowOpensInGridAsync(LiveSession session, Func<string, ServiceProvider> newClient, CancellationToken ct)
  {
    string path = session.PreferencesFilePath ?? throw new LiveCheckFailedException("The session has no preferences file.");
    LiveSession.Expect(File.Exists(path), "The view was saved to the preferences file.");
    session.Note("Preferences file: " + path);
    using (ServiceProvider provider = newClient(path))
    {
      MainWindowViewModel viewModel = provider.GetRequiredService<MainWindowViewModel>();
      MainWindow window = new() { DataContext = viewModel, Width = 1440, Height = 900, PageWebViewFactory = () => null };
      window.Show();
      try
      {
        Dispatcher.UIThread.RunJobs();
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        LiveSession.Expect(viewModel.Search.ResultView == ResultView.Grid, "A new window opens in the grid, the view saved on this machine.");
        LiveSession.Expect(NamedControlFinder.Find<RadioButton>(window, "GridViewButton").IsChecked == true, "The new window's Grid button is checked.");
        LiveSession.Expect(NamedControlFinder.Find<ListBox>(window, "ResultsGrid").IsVisible, "The new window's grid is the visible result view.");
      }
      finally
      {
        window.Close();
      }
    }
  }
}