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
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

public sealed partial class MainWindowTests
{
  // UI-19a: while a tab is held over a pane, Dock's guide shows the concept's 36 px accent-bordered
  // targets, and the drop area is tinted with ScDockHintBrush (the brush at double alpha, shown at
  // Dock's half opacity).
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

      List<Image> selectors = window.GetVisualDescendants().OfType<Image>()
        .Where(i => i.Name is { } name && name.EndsWith("Selector", StringComparison.Ordinal) && i.IsEffectivelyVisible).ToList();
      Assert.NotEmpty(selectors);
      Assert.All(selectors, s =>
      {
        Assert.Equal(36, s.Bounds.Width);
        Assert.Same(window.FindResource(window.ActualThemeVariant, "ScDockTarget" + (s.Name ?? "PART_Selector")[5..^8] + "Image"), s.Source);
      });
      Color hint = Assert.IsType<SolidColorBrush>(window.FindResource(window.ActualThemeVariant, "ScDockHintBrush")).Color;
      Panel area = window.GetVisualDescendants().OfType<Panel>().First(p => p.Name == "PART_RightIndicator" && p.Opacity > 0);
      Color shown = Assert.IsType<SolidColorBrush>(area.Background).Color;
      Assert.Equal(hint.A, (byte)(shown.A * area.Opacity));
      Assert.Equal((hint.R, hint.G, hint.B), (shown.R, shown.G, shown.B));
      Assert.True(new FileInfo(ViewCapture.SavePng(window, "dock-drag-" + variant.ToLowerInvariant())).Length > 0);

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