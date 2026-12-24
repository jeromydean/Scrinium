using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Shell;

namespace Scrinium.Desktop.Tests;

// PREF-1: the Preferences screen, the rail entry and the top bar's theme switch, driven with real clicks and keys.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public void RailPreferences_SignedOut_OpensPreferencesAndEscapeGoesBack()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Button rail = Find<Button>(window, "RailPreferences");
      Assert.True(rail.IsEffectivelyVisible);
      Assert.True(rail.IsEffectivelyEnabled);
      Assert.Equal("Preferences", AutomationProperties.GetName(rail));
      Assert.Equal("Preferences: theme, default sort, viewer", ToolTip.GetTip(rail));

      Click(window, rail);

      Assert.True(viewModel.IsPreferencesShown);
      Assert.True(Find<Control>(window, "PreferencesArea").IsEffectivelyVisible);
      Assert.False(Find<Control>(window, "DocumentDock").IsEffectivelyVisible);
      Assert.Contains("active", rail.Classes);

      PressKey(window, Key.Escape, PhysicalKey.Escape);

      Assert.True(viewModel.IsDockShown);
      Assert.False(Find<Control>(window, "PreferencesArea").IsEffectivelyVisible);
      Assert.DoesNotContain("active", rail.Classes);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RailPreferences_NonAdmin_IsShownAndWorks()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi();
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Profile is not null);
      Assert.False(Find<Button>(window, "RailSettings").IsEffectivelyVisible);

      Click(window, Find<Button>(window, "RailPreferences"));

      Assert.True(Find<Control>(window, "PreferencesArea").IsEffectivelyVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void RailPreferences_Label_FitsTheButton()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Button rail = Find<Button>(window, "RailPreferences");
      TextBlock label = Find<TextBlock>(window, "RailPreferencesLabel");
      label.Measure(Size.Infinity);

      Assert.Equal(64, rail.Bounds.Width, 0.5);
      Assert.True(label.DesiredSize.Width <= rail.Bounds.Width, $"The label needs {label.DesiredSize.Width:0.#} px.");
      Assert.True(label.IsEffectivelyVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void ThemeDarkOption_Clicked_DarkensTheWindowAndItsDialogs()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      viewModel.ShowPreferencesCommand.Execute(null);
      Dispatcher.UIThread.RunJobs();

      Click(window, Find<RadioButton>(window, "ThemeDarkOption"));

      Assert.Equal(ThemePreference.Dark, viewModel.PreferencesService.Current.Theme);
      Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant); // The headless app is always there.
      Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
      Window dialog = Find<TopBar>(window, "TopBarArea").ShowKeyboardShortcuts() ?? throw new InvalidOperationException("No dialog.");
      Dispatcher.UIThread.RunJobs();
      Assert.Equal(ThemeVariant.Dark, dialog.ActualThemeVariant);
      dialog.Close();
      ViewCaptureBoth(window, "preferences-screen", dark: true);

      Click(window, Find<RadioButton>(window, "ThemeSystemOption"));

      Assert.Equal(ThemeVariant.Default, Application.Current.RequestedThemeVariant);
      Assert.Equal(ThemePreference.System, viewModel.PreferencesService.Current.Theme);
    }
    finally
    {
      window.Close();
      Application.Current!.RequestedThemeVariant = ThemeVariant.Default; // Shared by every headless test.
    }
  }

  [AvaloniaFact]
  public void ThemeToggleButton_FromLight_FlipsToDarkAndBack()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Button toggle = Find<Button>(window, "ThemeToggleButton");
      Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
      Assert.Equal(TopBar.SwitchToDarkText, ToolTip.GetTip(toggle));
      Assert.True(toggle.IsEffectivelyVisible);
      ViewCaptureBoth(window, "preferences-topbar", dark: false);
      viewModel.ShowPreferencesCommand.Execute(null);

      Click(window, toggle);

      Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
      Assert.Equal(ThemePreference.Dark, viewModel.PreferencesService.Current.Theme);
      Assert.Equal("Switch to light theme", ToolTip.GetTip(toggle));
      Assert.Equal("Switch to light theme", AutomationProperties.GetName(toggle));
      Assert.True(Find<RadioButton>(window, "ThemeDarkOption").IsChecked);
      Assert.False(Find<RadioButton>(window, "ThemeSystemOption").IsChecked);
      viewModel.ShowSearchCommand.Execute(null);
      ViewCaptureBoth(window, "preferences-topbar", dark: true);
      viewModel.ShowPreferencesCommand.Execute(null);

      Click(window, toggle);

      Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
      Assert.Equal(TopBar.SwitchToDarkText, ToolTip.GetTip(toggle));
      Assert.True(Find<RadioButton>(window, "ThemeLightOption").IsChecked);
      ViewCaptureBoth(window, "preferences-screen", dark: false);
    }
    finally
    {
      window.Close();
      Application.Current!.RequestedThemeVariant = ThemeVariant.Default; // Shared by every headless test.
    }
  }

  [AvaloniaFact]
  public async Task DefaultSortBox_TitleChosenWhileResultsShow_SearchesOnceSortedByTitle()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);
      Click(window, Find<Button>(window, "RailPreferences"));
      ComboBox box = Find<ComboBox>(window, "DefaultSortBox");

      box.SelectedIndex = 3;
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      Assert.Equal("Title", ((SearchSortFieldOption?)box.SelectedItem)?.Label);
      Assert.Equal(SearchSortField.Title, viewModel.Search.SelectedSortField);
      Assert.Equal("Sorted by Title, A to Z · Used when the app starts and after signing in.", TextOf(Find<TextBlock>(window, "DefaultSortNote")));
      Assert.True(Find<Button>(window, "DefaultSortDirectionButton").IsEffectivelyEnabled);
      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), SearchSort.TitleAscending, 0, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void DefaultSortDirectionButton_Relevance_IsDisabled()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      viewModel.ShowPreferencesCommand.Execute(null);
      Dispatcher.UIThread.RunJobs();

      Button reverse = Find<Button>(window, "DefaultSortDirectionButton");

      Assert.False(reverse.IsEffectivelyEnabled);
      Assert.Equal("Reverse order (not for relevance)", AutomationProperties.GetName(reverse));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void DefaultViewGrid_Clicked_SwitchesTheSearchScreenToTheGrid()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Click(window, Find<Button>(window, "RailPreferences"));

      Click(window, Find<RadioButton>(window, "DefaultViewGrid"));

      Assert.Equal(ResultView.Grid, viewModel.Search.ResultView);
      Assert.Equal("Grid view", AutomationProperties.GetName(Find<RadioButton>(window, "DefaultViewGrid")));
      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.True(Find<RadioButton>(window, "GridViewButton").IsChecked);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void DefaultZoomBox_FitPageChosen_IsTheDefaultZoom()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      viewModel.ShowPreferencesCommand.Execute(null);
      Dispatcher.UIThread.RunJobs();
      ComboBox box = Find<ComboBox>(window, "DefaultZoomBox");
      Assert.Equal("Fit width", ((ViewerZoomChoice?)box.SelectedItem)?.Label);

      box.SelectedIndex = 1;

      Assert.Equal(Client.Viewing.ViewerZoom.FitPage, viewModel.PreferencesService.Current.DefaultZoom);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void ResetPreferencesButton_Clicked_RestoresTheDefaults()
  {
    LocalPreferencesService preferences = TestPreferences.Service(new LocalPreferences(ResultView.Table, DefaultSortField: SearchSortField.Title, FilterPanelPinned: true, InspectorPinned: true, PageStripPinned: false));
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object, preferences: preferences);
    try
    {
      viewModel.ShowPreferencesCommand.Execute(null);
      Dispatcher.UIThread.RunJobs();

      Click(window, Find<Button>(window, "ResetPreferencesButton"));

      Assert.Equal(LocalPreferences.Default, preferences.Current);
      Assert.Equal(ResultView.List, viewModel.Search.ResultView);
      Assert.True(Find<RadioButton>(window, "DefaultViewList").IsChecked);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void PreferencesScreen_FileLocation_IsShownAndSelectable()
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      viewModel.ShowPreferencesCommand.Execute(null);
      Dispatcher.UIThread.RunJobs();

      SelectableTextBlock location = Find<SelectableTextBlock>(window, "PreferencesFileLocation");

      Assert.Equal(viewModel.Preferences.FileLocation, location.Text);
      Assert.True(location.IsEffectivelyVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("PreferencesNotificationsRow", "Notifications", "NOTIFY-1")]
  [InlineData("PreferencesSavedSearchesRow", "Saved searches", "SEARCH-18")]
  public void PreferencesScreen_PlannedRows_AreDisabledAndNameTheirPlanItems(string name, string label, string planId)
  {
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      viewModel.ShowPreferencesCommand.Execute(null);
      Dispatcher.UIThread.RunJobs();
      Button row = Find<Button>(window, name);

      Assert.True(row.IsEffectivelyVisible);
      Assert.False(row.IsEffectivelyEnabled);
      Assert.StartsWith($"Coming soon: {label} ({planId})\n", ToolTip.GetTip(row) as string, StringComparison.Ordinal);
      Assert.Equal(label + ", coming soon", AutomationProperties.GetName(row));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SettingsNav_AfterPref1_HasNoPersonalEntries()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    AnswerHealth(apiClient, HealthReportOf([]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), settingsClock: SettingsClock());
    try
    {
      await OpenSettingsAsync(window, viewModel);

      foreach (string name in new[] { "NavPreferences", "NavNotifications", "NavSavedSearches" })
      {
        Assert.Throws<InvalidOperationException>(() => Find<Control>(window, name));
      }

      Assert.DoesNotContain("PERSONAL", TextsIn(Find<Control>(window, "SettingsNav")));
    }
    finally
    {
      window.Close();
    }
  }

  [Theory]
  [InlineData(ThemePreference.System, "Default")]
  [InlineData(ThemePreference.Light, "Light")]
  [InlineData(ThemePreference.Dark, "Dark")]
  public void ToVariant_EveryTheme_IsAvaloniasVariant(ThemePreference theme, string expected)
  {
    Assert.Equal(expected, AppTheme.ToVariant(theme).Key.ToString());
  }

  [Fact]
  public void ToVariant_UndefinedTheme_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => AppTheme.ToVariant((ThemePreference)9));
  }

  private static string TextOf(TextBlock text) =>
    string.Concat(text.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? []);

  // Saves the window under "<name>-light" or "<name>-dark", whichever theme it shows.
  private static void ViewCaptureBoth(Window window, string name, bool dark)
  {
    Dispatcher.UIThread.RunJobs();
    ViewCapture.SavePng(window, name + (dark ? "-dark" : "-light"));
  }
}