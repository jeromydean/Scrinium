using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Moq;
using Scrinium.Client;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Docking;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

public sealed partial class MainWindowTests
{
  // UI-19a: while a tab is held over a pane, Dock's guide shows the concept's 36 px accent-bordered
  // targets, and the drop area is tinted with ScDockHintBrush. UI-19b: the hot target is filled and
  // the drop area, at full opacity, has a 2 px accent border. The guide is drawn in Dock's own window
  // over the main one, so a page's native web view can't cover it, in the main window's theme.
  [AvaloniaTheory]
  [InlineData("Light")]
  [InlineData("Dark")]
  public async Task TabHeldOverAPane_DragGuide_ShowsRestyledTargetsAndTintedArea(string variant)
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> bundles = AnswerBundles(apiClient, 10423, 10431);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      window.RequestedThemeVariant = variant == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
      await OpenDocumentAsync(window, viewModel, bundles[0]);
      await OpenDocumentAsync(window, viewModel, bundles[1]);
      Point target = RightEdgeOf(window, DocumentArea(window));
      Point start = HoldTabOver(window, TabItem(window, viewModel.Documents.Documents[1]), target);

      // Dock shows the pane's targets and the window's edge targets in a window each.
      List<DockAdornerWindow> guides = window.OwnedWindows.OfType<DockAdornerWindow>().Where(w => w.IsVisible).ToList();
      Assert.NotEmpty(guides);
      Assert.All(guides, g => Assert.Equal(window.ActualThemeVariant, g.ActualThemeVariant));
      Assert.DoesNotContain(window.GetVisualDescendants().OfType<DockTargetBase>(), t => t.IsEffectivelyVisible);
      List<Image> selectors = guides.SelectMany(g => g.GetVisualDescendants()).OfType<Image>()
        .Where(i => i.Name is { } name && name.EndsWith("Selector", StringComparison.Ordinal) && i.IsEffectivelyVisible).ToList();
      Assert.NotEmpty(selectors);
      Image hot = Assert.Single(selectors, s => s.Classes.Contains(DockDropHighlight.HotClass));
      Assert.Equal("PART_RightSelector", hot.Name);
      Assert.All(selectors, s =>
      {
        Assert.Equal(36, s.Bounds.Width);
        string image = "ScDockTarget" + (s.Name ?? "PART_Selector")[5..^8] + (s == hot ? "HotImage" : "Image");
        Assert.Same(window.FindResource(window.ActualThemeVariant, image), s.Source);
      });

      Color hint = Assert.IsType<SolidColorBrush>(window.FindResource(window.ActualThemeVariant, "ScDockHintBrush")).Color;
      Color accent = Assert.IsType<SolidColorBrush>(window.FindResource(window.ActualThemeVariant, "ScAccentBrush")).Color;
      Panel area = guides.SelectMany(g => g.GetVisualDescendants()).OfType<Panel>().Single(p => p.Name == "PART_RightIndicator" && p.Opacity > 0);
      Assert.Equal(1, area.Opacity);
      Assert.Equal(hint, Assert.IsType<SolidColorBrush>(area.Background).Color);
      Border border = Assert.Single(area.Children.OfType<Border>(), b => b.Classes.Contains(DockDropHighlight.DropAreaClass));
      Assert.Equal(new Thickness(2), border.BorderThickness);
      Assert.Equal(accent, Assert.IsType<SolidColorBrush>(border.BorderBrush).Color);
      Assert.Equal(area.Bounds.Size, border.Bounds.Size);
      Assert.True(new FileInfo(ViewCapture.SavePng(window, "dock-drag-" + variant.ToLowerInvariant())).Length > 0);
      Window guide = (Window?)TopLevel.GetTopLevel(hot) ?? throw new InvalidOperationException("The hot target is in no window.");
      Assert.True(new FileInfo(ViewCapture.SavePng(guide, "dock-drag-guide-" + variant.ToLowerInvariant())).Length > 0);

      window.MouseUp(start, MouseButton.Left);
      Dispatcher.UIThread.RunJobs();
    }
    finally
    {
      window.Close();
    }
  }

  // Presses on the control and moves to the target with the left button held, without releasing.
  private static Point HoldTabOver(Window window, Control control, Point target)
  {
    Dispatcher.UIThread.RunJobs();
    Point start = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The control is not in the window.");
    window.MouseDown(start, MouseButton.Left);
    for (int i = 1; i <= 20; i++)
    {
      window.MouseMove(new Point(start.X + ((target.X - start.X) * i / 20), start.Y + ((target.Y - start.Y) * i / 20)), RawInputModifiers.LeftMouseButton);
      Dispatcher.UIThread.RunJobs();
    }

    return start;
  }
}