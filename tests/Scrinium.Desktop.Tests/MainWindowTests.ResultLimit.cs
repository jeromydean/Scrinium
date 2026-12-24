using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Moq;
using Scrinium.Client;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// UI-35: only the first 10,000 results can be browsed; the header hints at it and a strip below the list says it.
public sealed partial class MainWindowTests
{
  [AvaloniaTheory]
  [InlineData(ResultView.List, "ResultsList")]
  [InlineData(ResultView.Table, "ResultsTableView")]
  [InlineData(ResultView.Grid, "ResultsGrid")]
  public async Task ResultLimitStrip_LimitReached_ShowsBelowEachView(ResultView resultView, string viewName)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 48_210, count: SearchViewModel.MaxResults);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: resultView);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == SearchViewModel.MaxResults);

      Border strip = Find<Border>(window, "ResultLimitStrip");
      Control view = Find<Control>(window, viewName);
      Assert.True(IsOnScreen(strip));
      Assert.True(IsOnScreen(view));
      Assert.Equal(
        "Showing the first 10,000 of 48,210 documents. Narrow your search or change the sort to see others.",
        Find<TextBlock>(window, "ResultLimitText").Text);
      Rect viewArea = AreaOf(view, window);
      Rect stripArea = AreaOf(strip, window);
      Assert.True(viewArea.Height > 0);
      Assert.True(stripArea.Height > 0);
      Assert.True(stripArea.Top >= viewArea.Bottom, "The strip covers the results.");
      Assert.True(stripArea.Bottom <= window.Bounds.Height, "The strip runs off the window.");

      string name = "result-limit-" + resultView.ToString().ToLowerInvariant();
      ViewCapture.SavePng(window, name + "-light");
      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      ViewCapture.SavePng(window, name + "-dark");
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultLimit_MoreMatchThanLoaded_ShowsOnlyTheHint()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 48_210, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count >= 3);

      TextBlock hint = Find<TextBlock>(window, "ResultLimitHintText");
      Assert.True(IsOnScreen(hint));
      Assert.Equal("first 10,000 can be browsed", hint.Text);
      Assert.False(IsOnScreen(Find<Border>(window, "ResultLimitStrip")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultLimit_SmallResult_ShowsNeitherHintNorStrip()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);

      Assert.False(IsOnScreen(Find<TextBlock>(window, "ResultLimitHintText")));
      Assert.False(IsOnScreen(Find<Border>(window, "ResultLimitStrip")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task ResultLimitHint_MinimumWidth_DoesNotRunUnderTheSortControls(bool pinFilters)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 48_210, count: SearchViewModel.MaxResults);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), pinFilters: pinFilters);
    try
    {
      window.Width = window.MinWidth;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == SearchViewModel.MaxResults);

      Rect tools = AreaOf(Find<Control>(window, "ResultViewButtons"), window);
      foreach (string name in new[] { "ResultSummaryText", "ResultLimitHintText" })
      {
        Control text = Find<Control>(window, name);
        Assert.True(IsOnScreen(text), name);
        Assert.True(AreaOf(text, window).Right <= tools.Left, name + " runs under the view and sort controls.");
      }

      ViewCapture.SavePng(window, "result-limit-1100" + (pinFilters ? "-filters" : string.Empty));
    }
    finally
    {
      window.Close();
    }
  }

  private static Rect AreaOf(Control control, Window window) =>
    new(control.TranslatePoint(default, window) ?? throw new InvalidOperationException("The control is not in the window."), control.Bounds.Size);
}