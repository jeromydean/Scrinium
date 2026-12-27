using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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
/// preferences file (the run's own, under the temp folder) and checks that it opens in the grid. UI-47: it also tags the
/// documents, searches by a click on the tag alone, reads the search time and its tooltip, and drags the Tags column narrower,
/// which the second window has too.
/// </summary>
public sealed class ResultViewsCheck : ILiveCheck
{
  /// <summary>
  /// The titles' first words. Folded, A to Z, they are in this order; a plain ordinal sort would give Banana, apple,
  /// fig, Éclair.
  /// </summary>
  public static readonly IReadOnlyList<string> TitleWords = ["apple", "Banana", "Éclair", "fig"];

  // How much narrower the Tags column is dragged.
  private const int DraggedWidth = 60;

  public string Name => "result-views";

  public string Description => "the table sorts by Title on the server both ways, the grid shows thumbnails, a search by tag alone shows its time, a column is dragged, a new window opens in the saved view with that column's width";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    Func<string, ServiceProvider> newClient = session.NewClientServices
      ?? throw new LiveCheckFailedException("The session can't open a second window.");
    SearchViewModel search = session.ViewModel.Search;
    Guid? tagId = null;
    try
    {
      List<string> runIds = [];
      List<Guid> bundleIds = [];
      string runBase = "rv" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..12];
      for (int i = 0; i < TitleWords.Count; i++)
      {
        string runId = runBase + (char)('a' + i);
        string fileName = TitleWords[i] + " " + runId + ".pdf";
        LiveUpload upload = await LiveUpload.CreateAsync(session.ApiClient, runId, fileName, LiveUpload.SyntheticPdf(runId), "application/pdf", session.Clock, ct);
        runIds.Add(runId);
        bundleIds.Add(upload.BundleId);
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

      TagSummary tag = (await session.ApiClient.CreateTagAsync(runBase, "teal", ct)).Tag;
      tagId = tag.Id;
      await session.ApiClient.ChangeTagsAsync(bundleIds, [tag.Id], [], ct);
      await SearchByTagAloneAsync(session, string.Join(" OR ", runIds), ct);
      DragTagsColumn(session);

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
      if (tagId is { } created && session.Witness is { } witness)
      {
        // Repeated runs mustn't fill the pickers.
        try
        {
          await witness.ApiClient.ArchiveAdminListEntryAsync(MetadataListKind.Tags, created, CancellationToken.None);
        }
        catch (ScriniumApiException ex)
        {
          session.Note($"Couldn't archive the tag {created}: {ex.Message}");
        }
      }

      // The next checks expect the list, the columns' own widths and no filter.
      search.TableColumns.ResetWidth(ResultTableColumn.Tags);
      await search.ClearFiltersCommand.ExecuteAsync(null);
      search.ResultView = ResultView.List;
      await session.ViewModel.PreferencesService.PendingSave;

      session.Window.RequestedThemeVariant = ThemeVariant.Light;
      Dispatcher.UIThread.RunJobs();
    }
  }

  // Waits until the index has the tag, empties the search box and clicks a chip: the search has no text, only the tag.
  private static async Task SearchByTagAloneAsync(LiveSession session, string query, CancellationToken ct)
  {
    SearchViewModel search = session.ViewModel.Search;
    await session.SearchUntilAsync(query, () => search.Results.Count == TitleWords.Count && search.Results.All(r => r.HasTags), "the four rows with their tag", ct);
    session.Find<TextBox>("SearchBox").Clear();
    session.Click(Cell(session, "ResultsTable", 0, "ResultTagChip"));
    await session.WaitForAsync(() => !search.IsSearching && search.Timings?.FilterCountsMs is not null && search.AnsweredQuery.Length == 0, "the search by tag alone and its filter counts", ct);
    LiveSession.Expect(search.Results.Count == TitleWords.Count, "A click on the tag, without text, finds the four documents.");

    TextBlock time = session.Find<TextBlock>("SearchTimeText");
    string details = ToolTip.GetTip(time) as string ?? string.Empty;
    session.Note("Time: " + time.Text + "; " + details.ReplaceLineEndings(" | "));
    LiveSession.Expect(time.IsEffectivelyVisible && !string.IsNullOrEmpty(time.Text), "A search without text shows its time.");
    LiveSession.Expect(
      details.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim().Split(':')[0]).SequenceEqual(["Total", "Server", "Search index, with its network", "Search index", "Filter counts"]),
      "The tooltip has the total, the server, the search index with and without its network, and the filter counts.");
    LiveSession.Expect(
      search.Timings is { } t && t.TotalMs >= t.ServerMs && t.ServerMs >= t.IndexRoundTripMs && t.IndexRoundTripMs >= t.IndexMs,
      "Each time contains the one below it.");
    session.Hover(time);
    await session.WaitForAsync(() => ToolTip.GetIsOpen(time), "the tooltip to open", ct);
    session.SaveScreenshot("result-views-time");
  }

  // Drags the edge between Title and Tags to the right with the real mouse: narrower always works, while wider stops where
  // Title has no room left, which depends on the columns in use.
  private static void DragTagsColumn(LiveSession session)
  {
    SearchViewModel search = session.ViewModel.Search;
    SearchSort sort = search.CurrentSort;
    Control handle = session.Find<Control>("ResizeTags");
    double before = session.Find<Control>("TagsHeader").Bounds.Width;
    Avalonia.Point start = LiveSession.SettledPoint(handle, session.Window);
    session.Window.MouseDown(start, MouseButton.Left);
    for (int step = 1; step <= 6; step++)
    {
      session.Window.MouseMove(start.WithX(start.X + (step * DraggedWidth / 6.0)), RawInputModifiers.LeftMouseButton);
      Dispatcher.UIThread.RunJobs();
    }

    session.Window.MouseUp(start.WithX(start.X + DraggedWidth), MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
    double header = session.Find<Control>("TagsHeader").Bounds.Width;
    LiveSession.Expect(Math.Abs(before - header - DraggedWidth) <= 1, $"Dragging the Tags column's edge makes it {DraggedWidth} px narrower (from {before} to {header}).");
    LiveSession.Expect(search.CurrentSort == sort, "The drag doesn't sort.");
    SaveLightAndDark(session, "result-views-columns");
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
        LiveSession.Expect(
          viewModel.Search.TableColumns.Layout.WidthOf(ResultTableColumn.Tags) == ResultTableColumnLimits.Of(ResultTableColumn.Tags).Default - DraggedWidth,
          "The new window's Tags column has the dragged width.");
      }
      finally
      {
        window.Close();
      }
    }
  }
}