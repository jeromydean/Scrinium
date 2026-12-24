using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client.Api;
using Scrinium.Client.Preferences;
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// PREF-1: the Preferences screen and the top bar's theme switch, kept in the run's own preferences file (never the
/// user's). Uploads two documents whose titles sort the other way round from their upload order, picks Dark on the
/// screen and flips back to light with the toggle, sets the default sort to Title and the default zoom to Fit page,
/// pins the filter panel and the inspector (UI-38), then opens a second window on the same file and checks that it
/// starts light, sorted by Title A to Z, with the filter panel docked, and opens a document at Fit page with the
/// inspector docked. The first window stays open for the checks after this one; the preferences are reset at the end.
/// </summary>
public sealed class PreferencesCheck : ILiveCheck
{
  /// <summary>The titles' first words, in upload order; A to Z puts the second first.</summary>
  public static readonly IReadOnlyList<string> TitleWords = ["kiwi", "apricot"];

  public string Name => "preferences";

  public string Description => "Preferences from the rail: dark theme, the top bar toggle, default sort and zoom; a new window on the same file starts with them";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    Func<string, ServiceProvider> newClient = session.NewClientServices
      ?? throw new LiveCheckFailedException("The session can't open a second window.");
    MainWindowViewModel viewModel = session.ViewModel;
    LocalPreferencesService preferences = viewModel.PreferencesService;

    // Earlier checks set the window's own theme for their screenshots; null follows the application again. The
    // check starts from the defaults, pins included.
    session.Window.RequestedThemeVariant = null;
    preferences.Update(_ => LocalPreferences.Default);
    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(!viewModel.Search.Filters.Panel.IsPinned && !viewModel.Search.Filters.Panel.IsOpen, "The defaults unpin and close the filter panel.");
    try
    {
      List<string> runIds = [];
      string runBase = "pf" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..12];
      for (int i = 0; i < TitleWords.Count; i++)
      {
        string runId = runBase + (char)('a' + i);
        await LiveUpload.CreateAsync(session.ApiClient, runId, TitleWords[i] + " " + runId + ".pdf", LiveUpload.SyntheticPdf(runId), "application/pdf", session.Clock, ct);
        runIds.Add(runId);
      }

      Button rail = session.Find<Button>("RailPreferences");
      session.Click(rail);
      LiveSession.Expect(viewModel.IsPreferencesShown && session.Find<Control>("PreferencesArea").IsEffectivelyVisible, "A click on the rail's Preferences shows the screen.");
      LiveSession.Expect(rail.Classes.Contains("active"), "The rail's Preferences is marked active.");

      session.Click(session.Find<RadioButton>("ThemeDarkOption"));
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(session.Window.ActualThemeVariant == ThemeVariant.Dark, "Dark on the Preferences screen makes the window dark.");
      session.SaveScreenshot("preferences-dark");

      session.Click(session.Find<Button>("ThemeToggleButton"));
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(session.Window.ActualThemeVariant == ThemeVariant.Light, "The top bar's toggle switches the dark window to light.");
      LiveSession.Expect(session.Find<RadioButton>("ThemeLightOption").IsChecked == true, "The screen's Light option follows the toggle.");
      session.SaveScreenshot("preferences-light");

      await ChooseAsync(session, session.Find<ComboBox>("DefaultSortBox"), SearchSortFieldOption.All.ToList().FindIndex(o => o.Field == SearchSortField.Title), ct);
      LiveSession.Expect(preferences.Current is { DefaultSortField: SearchSortField.Title, DefaultSortDescending: false }, "The default sort is Title, A to Z.");
      await ChooseAsync(session, session.Find<ComboBox>("DefaultZoomBox"), 1, ct);
      LiveSession.Expect(preferences.Current.DefaultZoom == ViewerZoom.FitPage, "The default zoom is Fit page.");
      session.Note("Preferences file: " + session.PreferencesFilePath);

      SearchViewModel search = viewModel.Search;
      session.PressKey(Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape);
      LiveSession.Expect(viewModel.IsDockShown, "Escape leaves Preferences for the search.");
      LiveSession.Expect(search.CurrentSort == SearchSort.TitleAscending, "The search screen took the new default sort.");
      TextBox searchBox = session.Find<TextBox>("SearchBox");
      session.Click(searchBox);
      searchBox.Clear();
      session.TypeText(string.Join(" OR ", runIds));
      session.PressKey(Avalonia.Input.Key.Enter, Avalonia.Input.PhysicalKey.Enter);
      await session.WaitForAsync(() => !search.IsSearching && search.Results.Count == TitleWords.Count, "the two uploads in one result set", ct);
      List<string> titles = [.. search.Results.Select(r => r.TableTitle)];
      session.Note("Titles: " + string.Join(", ", titles));
      LiveSession.Expect(ResultViewsCheck.StartsInOrder(titles, [TitleWords[1], TitleWords[0]]), "The results are in title order (apricot before kiwi), not upload order.");

      // UI-38: the pins are what is kept.
      session.Click(session.Find<ToggleButton>("FiltersButton"));
      LiveSession.Expect(search.Filters.Panel.IsFlyout, "The Filters button opens the filter panel over the results.");
      session.Click(session.Find<Button>("FilterPinButton"));
      LiveSession.Expect(search.Filters.Panel.IsDocked, "The pin docks the filter panel.");
      session.DoubleClick(session.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The first result row is not shown."));
      await session.WaitForAsync(() => viewModel.Documents.ActiveDocument is { IsLoading: false }, "the first result's document to open", ct);
      LiveSession.Expect(session.ActiveDocument.Zoom == ZoomOption.FitPage, "A document opened now starts at Fit page.");
      session.Click(session.Find<ToggleButton>("DetailsPanelButton"));
      await session.WaitForAsync(() => session.Find<Control>("Inspector").IsEffectivelyVisible, "the inspector to open", ct);
      session.Click(session.Find<Button>("DetailsPinButton"));
      LiveSession.Expect(session.ActiveDocument.DetailsPanel.IsDocked, "The pin docks the inspector.");
      await preferences.PendingSave;
      LiveSession.Expect(preferences.Current is { FilterPanelPinned: true, InspectorPinned: true, PageStripPinned: true, Theme: ThemePreference.Light }, "The three pins and the light theme are kept.");

      await ExpectNewWindowStartsWithThemAsync(session, newClient, search.Results[0], ct);
    }
    finally
    {
      // The next checks expect the defaults, and the application theme back at Match system.
      preferences.Update(_ => LocalPreferences.Default);
      await preferences.PendingSave;
      viewModel.ShowSearchCommand.Execute(null);
      if (Application.Current is { } application)
      {
        application.RequestedThemeVariant = ThemeVariant.Default;
      }

      session.Window.RequestedThemeVariant = ThemeVariant.Light;
      Dispatcher.UIThread.RunJobs();
    }
  }

  // Opens the box with a click and clicks the entry at index in its popup.
  private static async Task ChooseAsync(LiveSession session, ComboBox box, int index, CancellationToken ct)
  {
    session.Click(box);
    await session.WaitForAsync(() => box.IsDropDownOpen && box.ContainerFromIndex(index) is { IsEffectivelyVisible: true }, $"{box.Name} to open", ct);
    LiveSession.ClickInPopup(box.ContainerFromIndex(index) ?? throw new LiveCheckFailedException($"{box.Name} has no entry {index}."));
    await session.WaitForAsync(() => !box.IsDropDownOpen && box.SelectedIndex == index, $"{box.Name} to choose entry {index}", ct);
  }

  // A new window, with a client of its own on the run's preferences file.
  private static async Task ExpectNewWindowStartsWithThemAsync(LiveSession session, Func<string, ServiceProvider> newClient, SearchResultItem first, CancellationToken ct)
  {
    string path = session.PreferencesFilePath ?? throw new LiveCheckFailedException("The session has no preferences file.");
    using (ServiceProvider provider = newClient(path))
    {
      MainWindowViewModel viewModel = provider.GetRequiredService<MainWindowViewModel>();
      MainWindow window = new() { DataContext = viewModel, Width = 1440, Height = 900, PageWebViewFactory = () => null };
      window.Show();
      try
      {
        Dispatcher.UIThread.RunJobs();
        LiveSession.Expect(window.ActualThemeVariant == ThemeVariant.Light, "The new window starts light, the theme kept on this machine.");
        LiveSession.Expect(viewModel.Search.Filters.Panel.IsDocked, "The new window's pinned filter panel starts docked.");
        LiveSession.Expect(viewModel.Search.CurrentSort == SearchSort.TitleAscending, "The new window starts sorted by Title, A to Z.");

        // Signed out: the run's refresh token is the first window's, so a second client can't sign in with it. A
        // document's zoom and inspector are set when its tab is created, before its pages are asked for (which fails
        // signed out; the tab shows that error).
        await viewModel.Documents.OpenAsync(first.BundleId, first.SheetId);
        DocumentViewModel document = viewModel.Documents.ActiveDocument ?? throw new LiveCheckFailedException("The new window opened no document.");
        LiveSession.Expect(document.Zoom == ZoomOption.FitPage, "A document in the new window opens at Fit page.");
        LiveSession.Expect(document.DetailsPanel.IsDocked && document.PagesPanel.IsDocked, "A document in the new window opens with the pinned inspector and pages docked.");
        Dispatcher.UIThread.RunJobs();
        ct.ThrowIfCancellationRequested();
        session.Note("New window: light, Title A to Z, filters docked, Fit page, inspector docked.");
      }
      finally
      {
        window.Close();
      }
    }
  }
}