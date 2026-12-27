using Microsoft.Extensions.Options;
using Scrinium.Client.Preferences;
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// PREF-1: the Preferences screen applies each choice at once and follows changes made elsewhere.
public sealed class PreferencesViewModelTests
{
  private static readonly string FilePath = Path.Combine(Path.GetTempPath(), "scrinium-test", "desktop-preferences.json");

  private readonly LocalPreferencesService _service = TestPreferences.Service();
  private readonly PreferencesViewModel _viewModel;

  public PreferencesViewModelTests()
  {
    _viewModel = new PreferencesViewModel(_service, Options.Create(new ScriniumClientOptions { PreferencesFilePath = FilePath }));
  }

  [Fact]
  public void NewScreen_Defaults_ShowMatchSystemRelevanceListAndFitWidth()
  {
    Assert.True(_viewModel.IsThemeSystem);
    Assert.False(_viewModel.IsThemeLight);
    Assert.False(_viewModel.IsThemeDark);
    Assert.Equal(SearchSortField.Relevance, _viewModel.DefaultSortField);
    Assert.True(_viewModel.IsViewList);
    Assert.Equal(ViewerZoom.FitWidth, _viewModel.DefaultZoom);
    Assert.Equal("Sorted by relevance", _viewModel.DefaultSortDescription);
  }

  [Theory]
  [InlineData(ThemePreference.Light)]
  [InlineData(ThemePreference.Dark)]
  [InlineData(ThemePreference.System)]
  public void ThemeOption_Checked_SetsTheTheme(ThemePreference theme)
  {
    _service.Update(p => p with { Theme = theme == ThemePreference.System ? ThemePreference.Dark : ThemePreference.System });

    switch (theme)
    {
      case ThemePreference.Light:
        _viewModel.IsThemeLight = true;
        break;
      case ThemePreference.Dark:
        _viewModel.IsThemeDark = true;
        break;
      default:
        _viewModel.IsThemeSystem = true;
        break;
    }

    Assert.Equal(theme, _service.Current.Theme);
  }

  [Fact]
  public void ThemeOption_Unchecked_ChangesNothing()
  {
    _viewModel.IsThemeDark = false;

    Assert.Equal(ThemePreference.System, _service.Current.Theme);
  }

  [Theory]
  [InlineData(SearchSortField.Title, false)]
  [InlineData(SearchSortField.Uploaded, true)]
  [InlineData(SearchSortField.Pages, true)]
  public void DefaultSortField_Chosen_SetsItsDefaultDirection(SearchSortField field, bool descending)
  {
    _viewModel.DefaultSortField = field;

    Assert.Equal((field, descending), (_service.Current.DefaultSortField, _service.Current.DefaultSortDescending));
    Assert.Equal(descending, _viewModel.DefaultSortDescending);
  }

  [Fact]
  public void ReverseDefaultSortCommand_Relevance_IsDisabled()
  {
    Assert.False(_viewModel.CanReverseDefaultSort);
    Assert.False(_viewModel.ReverseDefaultSortCommand.CanExecute(null));
    Assert.Equal("Reverse order (not for relevance)", _viewModel.ReverseDefaultSortLabel);
  }

  [Fact]
  public void ReverseDefaultSortCommand_OnTitle_ReversesTheDirection()
  {
    _viewModel.DefaultSortField = SearchSortField.Title;
    Assert.True(_viewModel.ReverseDefaultSortCommand.CanExecute(null));

    _viewModel.ReverseDefaultSortCommand.Execute(null);

    Assert.True(_service.Current.DefaultSortDescending);
    Assert.Equal("Sorted by Title, Z to A", _viewModel.DefaultSortDescription);
    Assert.Equal("Reverse order (now Z to A)", _viewModel.ReverseDefaultSortLabel);
  }

  [Theory]
  [InlineData(ResultView.Table)]
  [InlineData(ResultView.Grid)]
  public void ViewOption_Checked_SetsTheView(ResultView view)
  {
    if (view == ResultView.Table)
    {
      _viewModel.IsViewTable = true;
    }
    else
    {
      _viewModel.IsViewGrid = true;
    }

    Assert.Equal(view, _service.Current.View);
  }

  [Fact]
  public void IsViewList_Checked_SetsTheList()
  {
    _service.Update(p => p with { View = ResultView.Grid });

    _viewModel.IsViewList = true;

    Assert.Equal(ResultView.List, _service.Current.View);
  }

  [Theory]
  [InlineData(ViewerZoom.FitPage)]
  [InlineData(ViewerZoom.ActualSize)]
  public void DefaultZoom_Chosen_SetsIt(ViewerZoom zoom)
  {
    _viewModel.DefaultZoom = zoom;

    Assert.Equal(zoom, _service.Current.DefaultZoom);
  }

  [Fact]
  public void ZoomChoices_Always_AreFitWidthFitPageAnd100()
  {
    Assert.Equal(
      [new(ViewerZoom.FitWidth, "Fit width"), new(ViewerZoom.FitPage, "Fit page"), new ViewerZoomChoice(ViewerZoom.ActualSize, "100%")],
      PreferencesViewModel.ZoomChoices);
  }

  [Fact]
  public void OutsideChange_TheTopBarToggle_RefreshesTheThemeOptions()
  {
    List<string?> changed = [];
    _viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    _service.Update(p => p with { Theme = ThemeToggle.Next(shownDark: false) });

    Assert.True(_viewModel.IsThemeDark);
    Assert.False(_viewModel.IsThemeSystem);
    Assert.Contains(nameof(PreferencesViewModel.IsThemeDark), changed);
    Assert.Contains(nameof(PreferencesViewModel.IsThemeSystem), changed);
  }

  [Fact]
  public void ResetCommand_AfterChanges_RestoresTheDefaults()
  {
    _service.Update(_ => new LocalPreferences(ResultView.Grid, ThemePreference.Dark, SearchSortField.Title, true, ViewerZoom.FitPage, false, true) { TableColumns = new ResultTableColumnWidths(Tags: 300) });

    _viewModel.ResetCommand.Execute(null);

    Assert.Equal(LocalPreferences.Default, _service.Current);
    Assert.True(_viewModel.IsThemeSystem);
  }

  [Fact]
  public void FileLocation_Always_IsTheOptionsPath()
  {
    Assert.Equal(Path.GetFullPath(FilePath), _viewModel.FileLocation);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new PreferencesViewModel(null!, Options.Create(new ScriniumClientOptions()))); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new PreferencesViewModel(_service, null!)); // null! tests the guard.
  }
}