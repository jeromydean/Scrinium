using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Moq;
using Scrinium.Client;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// UI-27: the results column keeps at least 480 px; the preview gives way when it would not.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task ResultsColumn_MinimumWidthWithFilters_PreviewGivesWayUntilTheFiltersClose()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Invoice.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), pinFilters: true);
    try
    {
      window.Width = 1100;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Assert.True(viewModel.Search.Filters.Panel.IsDocked);

      Click(window, ResultRow(window, 0));
      Dispatcher.UIThread.RunJobs();

      Assert.True(viewModel.IsPreviewCrowded);
      Assert.False(viewModel.Search.Preview.IsOpen);
      Assert.True(Find<Control>(window, "ResultsCard").Bounds.Width >= SearchView.MinResultsWidth);

      Click(window, Find<Button>(window, "FiltersButton"));
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      Assert.False(viewModel.IsPreviewCrowded);
      Assert.True(Find<Control>(window, "ResultsCard").Bounds.Width >= SearchView.MinResultsWidth);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultsColumn_WideWindowWithFilters_KeepsThePreview()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Invoice.pdf", null) with { BundleId = bundleId, SheetId = bundleId });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), pinFilters: true);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);

      Click(window, ResultRow(window, 0));
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);

      Assert.False(viewModel.IsPreviewCrowded);
      Assert.True(Find<Control>(window, "ResultsCard").Bounds.Width >= SearchView.MinResultsWidth);
    }
    finally
    {
      window.Close();
    }
  }

  [Theory]
  [InlineData(0, true, false)]
  [InlineData(1024, true, true)]
  [InlineData(1139, true, true)]
  [InlineData(1140, true, false)]
  [InlineData(1024, false, false)]
  [InlineData(879, false, true)]
  [InlineData(880, false, false)]
  public void IsPreviewCrowded_WidthAndFilters_IsTrueWhenTheResultsWouldGetUnder480(double width, bool filtersOpen, bool expected)
  {
    Assert.Equal(expected, SearchView.IsPreviewCrowded(width, filtersOpen));
  }
}