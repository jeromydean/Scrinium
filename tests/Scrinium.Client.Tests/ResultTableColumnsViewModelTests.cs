using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-47: dragging the results table's columns and keeping their widths.
public sealed class ResultTableColumnsViewModelTests
{
  private readonly Mock<ILocalPreferencesStore> _store = TestPreferences.Mock();
  private readonly LocalPreferencesService _preferences;
  private readonly SearchFiltersViewModel _filters = new();
  private readonly ResultTableColumnsViewModel _columns;

  public ResultTableColumnsViewModelTests()
  {
    _preferences = new LocalPreferencesService(_store.Object);
    _columns = new ResultTableColumnsViewModel(_preferences, _filters);
    _columns.SetAvailableWidth(1200);
  }

  private double WidthOf(ResultTableColumn column) => _columns.Layout.WidthOf(column);

  private void VerifySaved(Times times) => _store.Verify(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()), times);

  [Fact]
  public async Task Resize_SeveralSteps_ShowsEachAndSavesOnceAtTheEnd()
  {
    _columns.BeginResize(ResultTableColumn.Tags);
    _columns.ResizeTo(180);
    Assert.Equal(180, WidthOf(ResultTableColumn.Tags));
    _columns.ResizeTo(220);
    Assert.Equal(220, WidthOf(ResultTableColumn.Tags));
    VerifySaved(Times.Never());

    _columns.EndResize();
    await _preferences.PendingSave;

    Assert.Equal(new ResultTableColumnWidths(Tags: 220), _preferences.Current.TableColumns);
    VerifySaved(Times.Once());
  }

  // 1,200 px without WORK-1's columns leave Title 438 px.
  [Theory]
  [InlineData(ResultTableColumn.Tags, 5, 80)]
  [InlineData(ResultTableColumn.Tags, 5000, 398)]
  [InlineData(ResultTableColumn.Pages, 5000, 160)]
  public void ResizeTo_PastALimit_StopsThere(ResultTableColumn column, double asked, double expected)
  {
    _columns.BeginResize(column);

    _columns.ResizeTo(asked);

    Assert.Equal(expected, WidthOf(column));
    Assert.True(_columns.Layout.Shows(ResultTableColumn.Author));
    Assert.True(WidthOf(ResultTableColumn.Title) >= ResultTableLayout.MinTitleWidth);
  }

  // Shrinking Document type makes room for Author; dragged back, it may push it out again.
  [Fact]
  public void ResizeTo_ShrunkAndWidenedInOneDrag_ReachesTheOldWidthAgain()
  {
    _columns.SetAvailableWidth(940);
    Assert.False(_columns.Layout.Shows(ResultTableColumn.Author));
    _columns.BeginResize(ResultTableColumn.DocumentType);
    _columns.ResizeTo(80);
    Assert.True(_columns.Layout.Shows(ResultTableColumn.Author));

    _columns.ResizeTo(140);

    Assert.Equal(140, WidthOf(ResultTableColumn.DocumentType));
    Assert.False(_columns.Layout.Shows(ResultTableColumn.Author));
  }

  [Fact]
  public async Task Resize_BackToTheDefault_SavesNothing()
  {
    _columns.BeginResize(ResultTableColumn.Tags);
    _columns.ResizeTo(300);
    _columns.ResizeTo(160);
    _columns.EndResize();
    await _preferences.PendingSave;

    Assert.Equal(ResultTableColumnWidths.Default, _preferences.Current.TableColumns);
    VerifySaved(Times.Never());
  }

  [Fact]
  public void ResizeTo_WithoutADrag_ChangesNothing()
  {
    _columns.ResizeTo(300);

    Assert.Equal(160, WidthOf(ResultTableColumn.Tags));
  }

  [Fact]
  public async Task ResetWidth_ResizedColumn_GivesItsDefaultAndKeepsTheOthers()
  {
    _preferences.Update(p => p with { TableColumns = new ResultTableColumnWidths(Tags: 300, Author: 90) });

    _columns.ResetWidth(ResultTableColumn.Tags);
    await _preferences.PendingSave;

    Assert.Equal(160, WidthOf(ResultTableColumn.Tags));
    Assert.Equal(new ResultTableColumnWidths(Author: 90), _preferences.Current.TableColumns);
  }

  [Fact]
  public void Preferences_ResetToDefaults_ResetsTheWidths()
  {
    _preferences.Update(p => p with { TableColumns = new ResultTableColumnWidths(Tags: 300) });
    Assert.Equal(300, WidthOf(ResultTableColumn.Tags));

    _preferences.Update(_ => LocalPreferences.Default);

    Assert.Equal(160, WidthOf(ResultTableColumn.Tags));
  }

  [Fact]
  public void Constructor_SavedWidths_UsesThem()
  {
    LocalPreferencesService saved = TestPreferences.Service(LocalPreferences.Default with { TableColumns = new ResultTableColumnWidths(Number: 100) });

    Assert.Equal(100, new ResultTableColumnsViewModel(saved, _filters).Layout.WidthOf(ResultTableColumn.Number));
  }

  [Fact]
  public void Filters_ADocumentUsesDueDates_ShowsTheColumn()
  {
    Assert.False(_columns.Layout.Shows(ResultTableColumn.Due));

    _filters.Used = UsedFilters.None with { Due = true };

    Assert.True(_columns.Layout.Shows(ResultTableColumn.Due));
    Assert.False(_columns.Layout.Shows(ResultTableColumn.Status));
  }

  [Fact]
  public void SetAvailableWidth_Unchanged_RaisesNothing()
  {
    int raised = 0;
    _columns.PropertyChanged += (_, _) => raised++;

    _columns.SetAvailableWidth(1200);

    Assert.Equal(0, raised);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new ResultTableColumnsViewModel(null!, _filters)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new ResultTableColumnsViewModel(_preferences, null!)); // null! tests the guard.
  }
}