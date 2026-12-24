using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests.Views.Search;

// UI-30: the grid's panel in a real ListBox on the headless platform.
public sealed class VirtualizingTilePanelTests
{
  [AvaloniaFact]
  public void Measure_TwoHundredItems_RealizesTheRowsOnScreenPlusOneAfter()
  {
    (Window window, ListBox list, ObservableCollection<string> _) = Show(200);
    try
    {
      VirtualizingTilePanel panel = PanelOf(list);

      // 600 px shows rows 0 to 2; row 3 is realized too.
      Assert.True(panel.Layout.Columns > 1);
      Assert.Equal(Enumerable.Range(0, 4 * panel.Layout.Columns), panel.RealizedIndexes);
      Assert.Equal(panel.RealizedIndexes.Count, panel.Children.Count);
      Assert.Equal(panel.Layout.ExtentHeight(200), panel.Bounds.Height);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void Arrange_RealizedTiles_SitWhereTheLayoutPutsThem()
  {
    (Window window, ListBox list, ObservableCollection<string> _) = Show(20);
    try
    {
      VirtualizingTilePanel panel = PanelOf(list);

      foreach (int index in panel.RealizedIndexes)
      {
        Control container = list.ContainerFromIndex(index) ?? throw new InvalidOperationException($"No container {index}.");
        Assert.Equal(panel.Layout.Bounds(index), container.Bounds);
        Assert.Equal("Item " + index, container.DataContext);
      }
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void Scroll_Down_RecyclesTheRowsThatLeftAndPreparesTheNewOnes()
  {
    (Window window, ListBox list, ObservableCollection<string> _) = Show(200);
    try
    {
      VirtualizingTilePanel panel = PanelOf(list);
      int columns = panel.Layout.Columns;
      int cleared = 0;
      List<int> prepared = [];
      list.ContainerClearing += (_, _) => cleared++;
      list.ContainerPrepared += (_, e) => prepared.Add(e.Index);

      ScrollTo(list, 10 * panel.Layout.RowPitch);

      // Rows 10 to 12 on screen, row 9 before and row 13 after.
      Assert.Equal(Enumerable.Range(9 * columns, 5 * columns), panel.RealizedIndexes);
      Assert.Equal(4 * columns, cleared);
      Assert.Equal(Enumerable.Range(9 * columns, 5 * columns), prepared.Order());
      Assert.Equal(panel.RealizedIndexes.Count, panel.Children.Count);
      Assert.Equal("Item " + (10 * columns), list.ContainerFromIndex(10 * columns)?.DataContext);
      Assert.Null(list.ContainerFromIndex(0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void Scroll_DownAndBack_ReusesPooledContainers()
  {
    (Window window, ListBox list, ObservableCollection<string> _) = Show(200);
    try
    {
      VirtualizingTilePanel panel = PanelOf(list);
      HashSet<Control> seen = [.. panel.RealizedIndexes.Select(i => ContainerAt(list, i))];
      ScrollTo(list, 10 * panel.Layout.RowPitch);
      seen.UnionWith(panel.RealizedIndexes.Select(i => ContainerAt(list, i)));
      int created = 0;
      list.ContainerPrepared += (_, e) => created += seen.Contains(e.Container) ? 0 : 1;

      ScrollTo(list, 0);

      // Back at the top, every tile comes from the pool: the first scroll reused the first four rows and made one more.
      Assert.Equal(0, created);
      Assert.Equal(5 * panel.Layout.Columns, seen.Count);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void ScrollIntoView_FarIndex_RealizesItAndScrollsToIt()
  {
    (Window window, ListBox list, ObservableCollection<string> _) = Show(200);
    try
    {
      VirtualizingTilePanel panel = PanelOf(list);

      list.ScrollIntoView(150);
      Dispatcher.UIThread.RunJobs();

      Control container = list.ContainerFromIndex(150) ?? throw new InvalidOperationException("Item 150 has no container.");
      Assert.Equal("Item 150", container.DataContext);
      Assert.Contains(150, panel.RealizedIndexes);
      Assert.True(ScrollOf(list).Offset.Y > 0);
      Point top = container.TranslatePoint(default, ScrollOf(list)) ?? throw new InvalidOperationException("Not in the list.");
      Assert.InRange(top.Y, 0, ScrollOf(list).Viewport.Height - container.Bounds.Height);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void ItemsChanged_RemovedAndInsertedAtTheStart_ShiftTheContainers()
  {
    (Window window, ListBox list, ObservableCollection<string> items) = Show(200);
    try
    {
      VirtualizingTilePanel panel = PanelOf(list);

      items.RemoveAt(0);
      Dispatcher.UIThread.RunJobs();
      Assert.Equal("Item 1", list.ContainerFromIndex(0)?.DataContext);
      Assert.Equal(panel.Layout.Bounds(0), list.ContainerFromIndex(0)?.Bounds);

      items.Insert(0, "New");
      Dispatcher.UIThread.RunJobs();
      Assert.Equal("New", list.ContainerFromIndex(0)?.DataContext);
      Assert.Equal("Item 1", list.ContainerFromIndex(1)?.DataContext);
      Assert.Equal(Enumerable.Range(0, 4 * panel.Layout.Columns), panel.RealizedIndexes);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void ItemsChanged_Reset_RealizesTheNewItemsFromTheTop()
  {
    (Window window, ListBox list, ObservableCollection<string> items) = Show(200);
    try
    {
      VirtualizingTilePanel panel = PanelOf(list);

      items.Clear();
      Dispatcher.UIThread.RunJobs();
      Assert.Empty(panel.RealizedIndexes);
      Assert.Empty(panel.Children);

      items.Add("Only");
      Dispatcher.UIThread.RunJobs();
      Assert.Equal([0], panel.RealizedIndexes);
      Assert.Equal("Only", list.ContainerFromIndex(0)?.DataContext);
    }
    finally
    {
      window.Close();
    }
  }

  // A 1000 x 600 list of fixed-size tiles, with no padding, so the panel's top is the viewport's.
  private static (Window Window, ListBox List, ObservableCollection<string> Items) Show(int count)
  {
    ObservableCollection<string> items = [.. Enumerable.Range(0, count).Select(i => "Item " + i)];
    ListBox list = new()
    {
      ItemsSource = items,
      Padding = new Thickness(0),
      ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingTilePanel { ItemWidth = 176, ItemHeight = 268, Spacing = 12 }),
    };
    Window window = new() { Width = 1000, Height = 600, Content = list };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    return (window, list, items);
  }

  private static VirtualizingTilePanel PanelOf(ListBox list) =>
    list.ItemsPanelRoot as VirtualizingTilePanel ?? throw new InvalidOperationException("The list has no tile panel.");

  private static Control ContainerAt(ListBox list, int index) =>
    list.ContainerFromIndex(index) ?? throw new InvalidOperationException($"No container {index}.");

  private static ScrollViewer ScrollOf(ListBox list) => list.GetVisualDescendants().OfType<ScrollViewer>().First();

  private static void ScrollTo(ListBox list, double y)
  {
    ScrollOf(list).Offset = new Vector(0, y);
    Dispatcher.UIThread.RunJobs();
  }
}