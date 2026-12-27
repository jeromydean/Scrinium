using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Xunit.Sdk;

namespace Scrinium.Desktop.Tests;

// Scrolling the results stays cheap. Container queries once made every new row allocate about 500 MB and take 250 ms,
// which no other test noticed. Memory is measured, not time: it hardly differs between runs and machines.
public sealed partial class MainWindowTests
{
  // A row takes about 2 MB in a debug build. The room above that is for richer rows, not for a slow style or binding.
  private const double MaxMegabytesPerRow = 10;

  [AvaloniaTheory]
  [InlineData(ResultView.List, "ResultsList")]
  [InlineData(ResultView.Table, "ResultsTable")]
  [InlineData(ResultView.Grid, "ResultsGrid")]
  public async Task Results_Scrolled_NewRowsAreCheapAndOnlyThoseOnScreenExist(ResultView resultView, string listName)
  {
    const int Count = 200;
    Mock<IScriniumApiClient> apiClient = new();
    AnswerWork(apiClient);
    List<SearchHit> hits = Enumerable.Range(1, Count)
      .Select(i => WorkHit(i, "Paper supplies " + i, ReceivedStatus, ApAssignee, new DateOnly(2026, 12, 18))).ToList();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(Count, 0, Count, hits));
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(TestImages.Png(Colors.LightSteelBlue, 212, 300));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: resultView);
    try
    {
      window.Width = 1600;
      window.Height = 1000;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == Count);
      Dispatcher.UIThread.RunJobs();
      ListBox list = Find<ListBox>(window, listName);
      ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
      int rows = 0;
      list.ContainerPrepared += (_, _) => rows++;

      // The first rows also pay for work that is done once.
      ScrollTo(scroll, 400);
      rows = 0;
      long before = GC.GetAllocatedBytesForCurrentThread();
      for (int step = 1; step <= 10; step++)
      {
        ScrollTo(scroll, 400 + (step * 100));
      }

      double megabytes = (GC.GetAllocatedBytesForCurrentThread() - before) / (1024.0 * 1024.0);

      Assert.True(rows > 0, "Scrolling brought no new row.");
      if (megabytes / rows > MaxMegabytesPerRow)
      {
        throw new XunitException(FormattableString.Invariant(
          $"Each new row of {listName} allocated {megabytes / rows:F1} MB (at most {MaxMegabytesPerRow} MB): scrolling will stall. Look for a style, binding or control in SearchView that is expensive for every control."));
      }

      Assert.InRange(list.GetRealizedContainers().Count(), 1, Count / 2);
    }
    finally
    {
      window.Close();
    }
  }

  private static void ScrollTo(ScrollViewer scroll, double offset)
  {
    scroll.Offset = new Vector(0, offset);
    Dispatcher.UIThread.RunJobs();
  }
}