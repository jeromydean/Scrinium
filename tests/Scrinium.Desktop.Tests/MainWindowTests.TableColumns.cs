using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// UI-47: the results table's columns are resized with the mouse, and the tags have a column of their own.
public sealed partial class MainWindowTests
{
  private static HitTag[] ManyTags() =>
    Enumerable.Range(1, 6).Select(i => new HitTag(Guid.NewGuid(), "Quarterly report " + i, "teal")).ToArray();

  private static async Task WithTableAsync(Func<MainWindow, MainWindowViewModel, Mock<IScriniumApiClient>, Task> test, LocalPreferencesService? preferences = null)
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(
      apiClient,
      FactsHit(10423, 1, "Office lease with every amendment.pdf", null) with { BundleId = bundleId, SheetId = bundleId, FileAuthor = "Alex Morgan", Tags = ManyTags() },
      FactsHit(10431, 1, "Invoice.pdf", null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: ResultView.Table, preferences: preferences);
    try
    {
      window.Width = 1440;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 2);
      await test(window, viewModel, apiClient);
    }
    finally
    {
      window.Close();
    }
  }

  private static void DragBy(MainWindow window, string handle, double dx)
  {
    Dispatcher.UIThread.RunJobs();
    Control control = Find<Control>(window, handle);
    Point start = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window) ?? throw new InvalidOperationException(handle);
    DragTo(window, control, new Point(start.X + dx, start.Y));
  }

  [AvaloniaFact]
  public async Task TableColumn_EdgeDragged_ResizesHeaderAndRowsSavesOnceAndDoesNotSort()
  {
    Mock<ILocalPreferencesStore> store = TestPreferences.Mock(new LocalPreferences(ResultView.Table));
    LocalPreferencesService preferences = new(store.Object);
    await WithTableAsync(async (window, viewModel, _) =>
    {
      SearchSort sort = viewModel.Search.CurrentSort;
      double edge = LeftOf(Find<Control>(window, "TagsHeader"), window);

      DragBy(window, "ResizeTags", -60);

      // The edge follows the pointer: it moved left, into Title.
      Control header = Find<Control>(window, "TagsHeader");
      Assert.Equal(220, header.Bounds.Width, 1.0);
      Assert.Equal(edge - 60, LeftOf(header, window), 1.0);
      Assert.All(Enumerable.Range(0, 2), i => Assert.Equal(LeftOf(header, window), LeftOf(Named(ResultIn(window, "ResultsTable", i), "TableTagsCell"), window), 1.0));

      DragBy(window, "ResizeNumber", 40);
      Assert.Equal(120, Find<Control>(window, "SortByNumberHeader").Bounds.Width, 1.0);
      Assert.Equal(120, Named(ResultIn(window, "ResultsTable", 0), "TableNumberCell").Bounds.Width, 1.0);

      await preferences.PendingSave;
      Assert.Equal(new ResultTableColumnWidths(Number: 120, Tags: 220), preferences.Current.TableColumns);
      store.Verify(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
      Assert.Equal(sort, viewModel.Search.CurrentSort);
      ViewCapture.SavePng(window, "table-columns-resized");
    }, preferences);

    // A new window on the same preferences.
    await WithTableAsync((window, _, _) =>
    {
      Assert.Equal(220, Find<Control>(window, "TagsHeader").Bounds.Width, 1.0);
      return Task.CompletedTask;
    }, preferences);
  }

  [AvaloniaFact]
  public Task TableColumn_EdgeDoubleClicked_GetsItsDefaultWidthWithoutSorting() =>
    WithTableAsync((window, viewModel, _) =>
    {
      SearchSort sort = viewModel.Search.CurrentSort;
      DragBy(window, "ResizeAuthor", -50);
      Assert.Equal(200, Find<Control>(window, "SortByAuthorHeader").Bounds.Width, 1.0);

      DoubleClickCenter(window, Find<Control>(window, "ResizeAuthor"));

      Assert.Equal(150, Find<Control>(window, "SortByAuthorHeader").Bounds.Width, 1.0);
      Assert.Equal(sort, viewModel.Search.CurrentSort);
      return Task.CompletedTask;
    });

  [AvaloniaFact]
  public Task TableTags_MoreThanFit_ShowsTheRestAsACountThatNamesThem() =>
    WithTableAsync(async (window, viewModel, apiClient) =>
    {
      Control row = ResultIn(window, "ResultsTable", 0);
      TagOverflowPanel panel = row.GetVisualDescendants().OfType<TagOverflowPanel>().Single();
      Assert.Equal("+5", panel.MoreText);
      TextBlock more = Assert.IsType<TextBlock>(Named(row, "MoreTags"));
      Assert.Equal("Quarterly report 2, Quarterly report 3, Quarterly report 4, Quarterly report 5, Quarterly report 6", ToolTip.GetTip(more));
      Assert.True(more.Bounds.Right <= panel.Bounds.Width + 1);

      DragBy(window, "ResizeTags", -200);
      Assert.Equal("+4", panel.MoreText);
      ViewCapture.SavePng(window, "table-tags-overflow");

      Click(window, row.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ResultTagChip"));
      await WaitForAsync(() => !viewModel.Search.IsSearching);
      apiClient.Verify(
        c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.TagIds.Count == 1), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
        Times.Once);
    });

  [AvaloniaFact]
  public Task TableTitle_SmallestWindowWithPreviewAndManyTags_KeepsItsRoom() =>
    WithTableAsync(async (window, viewModel, _) =>
    {
      Click(window, Named(ResultIn(window, "ResultsTable", 0), "TableTitle"));
      await WaitForAsync(() => viewModel.Search.Preview.IsOpen && !viewModel.Search.Preview.IsLoading);
      foreach (double width in (double[])[1440, 1250, 1100])
      {
        window.Width = width;
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Control>(window, "SortByTitleHeader").Bounds.Width >= ResultTableLayout.MinTitleWidth, "Title is squeezed at " + width);
        ViewCapture.SavePng(window, "table-title-" + width);
      }
    });

  [Theory]
  [InlineData(new double[] { 50, 50, 50 }, 158, 3)]
  [InlineData(new double[] { 50, 50, 50 }, 157, 2)]
  [InlineData(new double[] { 50, 50, 50 }, 127, 1)]
  [InlineData(new double[] { 200, 50 }, 100, 1)]
  [InlineData(new double[] { 200 }, 100, 1)]
  public void CountThatFits_Widths_LeavesRoomForTheCountAndShowsAtLeastOne(double[] widths, double available, int expected)
  {
    Assert.Equal(expected, TagOverflowPanel.CountThatFits(widths, available, moreWidth: 20));
  }

  private static void DoubleClickCenter(MainWindow window, Control control)
  {
    Dispatcher.UIThread.RunJobs();
    Point center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window) ?? throw new InvalidOperationException("The control is not in the window.");
    for (int i = 0; i < 2; i++)
    {
      window.MouseDown(center, MouseButton.Left);
      window.MouseUp(center, MouseButton.Left);
    }

    Dispatcher.UIThread.RunJobs();
  }
}