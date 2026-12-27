using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// UI-27: the results column keeps at least 480 px; the preview gives way when it would not.
public sealed partial class MainWindowTests
{
  [AvaloniaTheory]
  [InlineData(1100)]
  [InlineData(1440)]
  public async Task ResultsColumn_FiltersOpenedOverIt_KeepsItsWidthAndThePreview(double windowWidth)
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Invoice.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      window.Width = windowWidth;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Click(window, ResultRow(window, 0));
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      double width = Find<Control>(window, "ResultsCard").Bounds.Width;
      Assert.True(width >= SearchView.MinResultsWidth);

      Click(window, Find<Button>(window, "FiltersButton"));

      Assert.True(IsShown(window, "FiltersPanel"));
      Assert.Equal(width, Find<Control>(window, "ResultsCard").Bounds.Width);
      Assert.False(viewModel.IsPreviewCrowded);
      Assert.True(viewModel.Search.Preview.IsOpen);
    }
    finally
    {
      window.Close();
    }
  }

  // Container queries over the rows made each new row cost about 250 ms, so scrolling stalled.
  [AvaloniaFact]
  public void SearchView_Styles_HaveNoContainerQuery()
  {
    SearchView view = new();

    Assert.DoesNotContain(view.Styles, s => s is ContainerQuery);
  }

  [AvaloniaFact]
  public async Task ResultsTable_ColumnNarrowedAndWidened_HidesTheAuthorInHeaderAndRowsThenShowsIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Table);
    try
    {
      window.Width = 1440;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 2);
      Assert.Equal([true, true, true], AuthorCells(window));

      // The window has a minimum width, so the column itself is narrowed, as beside a document.
      Control column = Find<Control>(window, "ResultsCard");
      column.MaxWidth = 800;
      Assert.Equal([false, false, false], AuthorCells(window));

      column.MaxWidth = double.PositiveInfinity;
      Assert.Equal([true, true, true], AuthorCells(window));
    }
    finally
    {
      window.Close();
    }
  }

  // The header's cell and one per row.
  private static List<bool> AuthorCells(MainWindow window)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<Control>(window, "ResultsTableView").GetVisualDescendants().OfType<Control>()
      .Where(c => c is not ColumnResizeHandle && c.IsSet(ResultTableRow.ColumnProperty) && ResultTableRow.GetColumn(c) == ResultTableColumn.Author).Select(c => c.IsVisible).ToList();
  }

  [Theory]
  [InlineData(0, false)]
  [InlineData(879, true)]
  [InlineData(880, false)]
  [InlineData(1024, false)]
  public void IsPreviewCrowded_Width_IsTrueWhenTheResultsWouldGetUnder480(double width, bool expected)
  {
    Assert.Equal(expected, SearchView.IsPreviewCrowded(width));
  }

  [Theory]
  [InlineData(0, double.PositiveInfinity)]
  [InlineData(1000, 700)]
  public void FiltersMaxHeight_AreaHeight_LeavesSomeResultsInView(double areaHeight, double expected)
  {
    Assert.Equal(expected, MainWindow.FiltersMaxHeight(areaHeight));
  }
}