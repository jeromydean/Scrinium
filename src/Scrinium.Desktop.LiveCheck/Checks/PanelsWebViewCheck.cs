using System.Globalization;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Docking;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Documents;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-38 over a real web view, with the system mouse and keyboard: Details and Pages opened as flyouts are drawn over the
/// page at the right place, on every scaling the PC's screens have; they follow the window when it moves, changes its size
/// or is maximized, and leave with it when it is minimized or another window covers it; the tag picker inside takes typing
/// and closes without closing the panel; the title box gets the keyboard back after a click in the page; it all works in a
/// floating window too; and the page is never loaded again. Runs with <c>--real-window</c> only, on Windows.
/// </summary>
public sealed class PanelsWebViewCheck : ILiveCheck
{
  private const byte KeyA = 0x41;
  private const byte KeyB = 0x42;
  private const byte KeyC = 0x43;

  // Rounding between two windows' scalings.
  private const int Tolerance = 3;
  private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(600);

  public string Name => "panels-webview";

  public string Description => "Details and Sheets as flyouts over the real sheet: place, scaling, moving, minimizing, pickers, typing after a click in the sheet, floating window, load id";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    if (!OperatingSystem.IsWindows())
    {
      session.Note("Windows only: the questions for Linux are in PLAN.md, XPLAT-1.");
      return;
    }

    MainWindow window = session.Window;
    DocumentWorkspaceViewModel workspace = session.ViewModel.Documents;
    BundleSheets sheets = await session.ApiClient.GetBundleSheetsAsync(session.Upload.BundleId, ct);
    await workspace.OpenAsync(session.Upload.BundleId, sheets.Sheets[0].SheetId);
    DockWorkspaceSync sync = window.DockSync ?? throw new LiveCheckFailedException("The window has no dock.");
    DocumentViewModel document = session.ActiveDocument;
    await session.WaitForAsync(() => !document.IsLoading && sync.TabOf(document)?.CreatedView?.Page is { LoadCount: > 0 }, "the sheet to load in its web view", ct);
    await session.WaitForAsync(() => document.Inspector.Details is not null, "the bundle's facts", ct);
    DocumentTabView view = sync.TabOf(document)?.CreatedView ?? throw new LiveCheckFailedException("The bundle has no view.");
    string loadId = await LoadIdAsync(view.Page, ct);

    session.Note("1: over the sheet, at the right place and height.");
    await RealInput.ClickAsync(RealInput.Center(Named<ToggleButton>(view, "DetailsPanelButton")));
    LiveSession.Expect(document.DetailsPanel.IsFlyout, "The Details button opens the flyout, and the click doesn't close it again.");
    await ExpectDetailsOverPageAsync(session, view, "panels-1-details", ct);

    session.Note("2: follows the window.");
    PixelPoint start = window.Position;
    window.Position = new PixelPoint(start.X + 90, start.Y + 40);
    await ExpectDetailsOverPageAsync(session, view, "panels-2-moved", ct);
    window.Width += 90;
    window.Height -= 80;
    await ExpectDetailsOverPageAsync(session, view, "panels-2-resized", ct);
    window.WindowState = WindowState.Maximized;
    await ExpectDetailsOverPageAsync(session, view, "panels-2-maximized", ct);
    window.WindowState = WindowState.Normal;
    await ExpectDetailsOverPageAsync(session, view, "panels-2-restored", ct);
    double home = window.RenderScaling;
    foreach (Screen screen in window.Screens.All.Where(s => Math.Abs(s.Scaling - home) > 0.01).DistinctBy(s => s.Scaling))
    {
      window.Position = new PixelPoint(screen.WorkingArea.X + 60, screen.WorkingArea.Y + 60);
      await ExpectDetailsOverPageAsync(session, view, string.Format(CultureInfo.InvariantCulture, "panels-2-scaling-{0:0}", screen.Scaling * 100), ct);
    }

    window.Position = start;
    await ExpectDetailsOverPageAsync(session, view, "panels-2-back", ct);

    session.Note("3: leaves with the window.");
    await ExpectLeavesWithTheWindowAsync(session, view, ct);

    session.Note("4: a picker inside.");
    DocumentPropertiesViewModel properties = document.Inspector.Properties;
    Button add = Named<Button>(view.InspectorView, "AddTagButton");
    await RealInput.ClickAsync(RealInput.Center(add));
    await session.WaitForAsync(() => properties.IsTagPickerOpen, "+ Add's picker to open", ct);
    LiveSession.Expect(document.DetailsPanel.IsFlyout, "The picker's click leaves the flyout open.");
    await RealInput.ClickAsync(RealInput.Center(Named<TextBox>(view.InspectorView, "TagPickerFilterBox")));
    NativeDesktop.PressKey(KeyA);
    NativeDesktop.PressKey(KeyB);
    await session.WaitForAsync(() => string.Equals(Named<TextBox>(view.InspectorView, "TagPickerFilterBox").Text, "ab", StringComparison.OrdinalIgnoreCase), "'ab' typed in the picker", ct);
    await SettleAsync(ct);
    RealInput.SaveCapture(session, window, "panels-4-picker");
    LiveSession.Expect(document.DetailsPanel.IsFlyout, "Typing in the picker leaves the flyout open.");
    NativeDesktop.PressEscape();
    await session.WaitForAsync(() => !properties.IsTagPickerOpen, "Escape to close the picker", ct);
    LiveSession.Expect(document.DetailsPanel.IsFlyout, "Escape in the picker leaves the flyout open.");
    await RealInput.ClickAsync(RealInput.Center(add));
    await session.WaitForAsync(() => properties.IsTagPickerOpen, "the picker to open again", ct);
    await RealInput.ClickAsync(RealInput.Center(Named<Control>(view.InspectorView, "InspectorStatusText")));
    await session.WaitForAsync(() => !properties.IsTagPickerOpen, "a click in the panel to close the picker", ct);
    LiveSession.Expect(document.DetailsPanel.IsFlyout, "A click in the panel closes the picker only.");

    session.Note("5: the keyboard comes back to the title box after a click in the sheet.");
    await EditTitleAsync(session, view, properties, ct);
    NativeDesktop.PressKey(KeyA);
    await session.WaitForAsync(() => string.Equals(properties.TitleText, "a", StringComparison.OrdinalIgnoreCase), "'a' typed over the title", ct);
    await RealInput.ClickAsync(FreePagePoint(view));
    LiveSession.Expect(document.DetailsPanel.IsFlyout, "A click in the sheet while the title is edited leaves the flyout open.");
    session.Note("After the click in the sheet: editing " + properties.IsEditingTitle + ", saved title '" + properties.StoredTitle + "'.");
    if (properties.IsEditingTitle)
    {
      await RealInput.ClickAsync(RealInput.Center(Named<TextBox>(view.InspectorView, "InspectorTitleBox")));
    }
    else
    {
      await EditTitleAsync(session, view, properties, ct);
    }

    NativeDesktop.PressKey(KeyB);
    NativeDesktop.PressKey(KeyC);
    await session.WaitForAsync(() => properties.TitleText.EndsWith("bc", StringComparison.OrdinalIgnoreCase), "'bc' typed in the title box after the click in the sheet", ct);
    NativeDesktop.PressEscape();
    await session.WaitForAsync(() => !properties.IsEditingTitle, "Escape to cancel the edit", ct);
    LiveSession.Expect(document.DetailsPanel.IsFlyout, "Escape in the title box cancels the edit first.");
    await session.WaitForAsync(() => !properties.HasUnfinishedEdit, "the edit to be over", ct);
    await RealInput.ClickAsync(FreePagePoint(view));
    await session.WaitForAsync(() => !document.DetailsPanel.IsOpen, "a click in the sheet to close the flyout", ct);

    session.Note("7: opening, pinning and closing never loads the sheet again.");
    double wide = view.Page.Bounds.Width;
    document.DetailsPanel.TogglePin();
    await SettleAsync(ct);
    LiveSession.Expect(document.DetailsPanel.IsDocked && view.Page.Bounds.Width < wide - 200, "Pinned, Details sits beside a narrower page.");
    RealInput.SaveCapture(session, window, "panels-7-details-docked");
    document.DetailsPanel.TogglePin();
    await ExpectDetailsOverPageAsync(session, view, "panels-7-unpinned", ct);
    document.PagesPanel.TogglePin();
    await SettleAsync(ct);
    LiveSession.Expect(document.PagesPanel.IsFlyout && !document.DetailsPanel.IsOpen, "Unpinned, Pages is a flyout, and Details closes.");
    ExpectOver(view, Named<Control>(view, "PageStrip"), left: true, "Sheets");
    RealInput.SaveCapture(session, window, "panels-7-pages");
    await RealInput.ClickAsync(FreePagePoint(view));
    await session.WaitForAsync(() => !document.PagesPanel.IsOpen, "a click in the sheet to close Sheets", ct);

    session.Note("6: in a floating window.");
    workspace.MoveToNewWindow(document);
    await session.WaitForAsync(() => TopLevel.GetTopLevel(view) is Window floating && floating != window, "the bundle to float", ct);
    Window floatingWindow = TopLevel.GetTopLevel(view) as Window ?? throw new LiveCheckFailedException("The bundle is in no window.");

    // Wide enough for the full toolbar: the compact one has Details in its More menu.
    floatingWindow.Position = window.Position;
    floatingWindow.Width = DocumentTabView.CompactToolbarWidth + 100;
    floatingWindow.Activate();
    await SettleAsync(ct);
    LiveSession.Expect(!view.IsCompact, "The floating document has its full toolbar.");
    await RealInput.ClickAsync(RealInput.Center(Named<ToggleButton>(view, "DetailsPanelButton")));
    await session.WaitForAsync(() => document.DetailsPanel.IsFlyout, "Details to open in the floating window", ct);
    await ExpectDetailsOverPageAsync(session, view, "panels-6-floating", ct);
    await RealInput.ClickAsync(FreePagePoint(view));
    await session.WaitForAsync(() => !document.DetailsPanel.IsOpen, "a click in the floating page to close the flyout", ct);

    string after = await LoadIdAsync(view.Page, ct);
    LiveSession.Expect(after == loadId && view.Page.LoadCount == 1, $"The sheet was never loaded again (load id {after}, was {loadId}; loaded {view.Page.LoadCount} times).");
  }

  // Minimized, and with another window in front, the flyout isn't on the screen; it is back with the window.
  [SupportedOSPlatform("windows")]
  private static async Task ExpectLeavesWithTheWindowAsync(LiveSession session, DocumentTabView view, CancellationToken ct)
  {
    MainWindow window = session.Window;
    PixelPoint middle = RealInput.Center(view.InspectorView);
    nint flyout = HandleOf(view.InspectorView);
    window.WindowState = WindowState.Minimized;
    await SettleAsync(ct);
    LiveSession.Expect(NativeDesktop.WindowAt(middle) != flyout, "Minimizing the window takes the flyout away.");
    window.WindowState = WindowState.Normal;
    window.Activate();
    await SettleAsync(ct);
    if (view.Document?.DetailsPanel.IsOpen == true)
    {
      await ExpectDetailsOverPageAsync(session, view, "panels-3-back-from-minimized", ct);
    }

    // A window that isn't the main window's child stands for another program: Windows orders both the same way.
    Window other = new()
    {
      Title = "Another program",
      Background = Brushes.SteelBlue,
      Width = window.Width,
      Height = window.Height,
      WindowStartupLocation = WindowStartupLocation.Manual,
      Position = window.Position,
    };
    other.Show();
    other.Activate();
    try
    {
      await SettleAsync(ct);
      RealInput.SaveCapture(session, window, "panels-3-covered");
      LiveSession.Expect(NativeDesktop.WindowAt(middle) != flyout, "Another window in front covers the flyout too.");
    }
    finally
    {
      other.Close();
      window.Activate();
    }

    await ExpectDetailsOverPageAsync(session, view, "panels-3-back", ct);
  }

  [SupportedOSPlatform("windows")]
  private static async Task EditTitleAsync(LiveSession session, DocumentTabView view, DocumentPropertiesViewModel properties, CancellationToken ct)
  {
    await RealInput.ClickAsync(RealInput.Center(Named<Button>(view.InspectorView, "InspectorEditButton")));
    await session.WaitForAsync(() => properties.IsEditingTitle, "the title box to open", ct);
    await SettleAsync(ct);
  }

  [SupportedOSPlatform("windows")]
  private static async Task ExpectDetailsOverPageAsync(LiveSession session, DocumentTabView view, string step, CancellationToken ct)
  {
    await SettleAsync(ct);
    LiveSession.Expect(view.Document?.DetailsPanel.IsFlyout == true, $"{step}: Details is a flyout.");
    string place = ExpectOver(view, view.InspectorView, left: false, step);
    session.Note(step + ": " + place);
    if (TopLevel.GetTopLevel(view) is Window window)
    {
      RealInput.SaveCapture(session, window, step);
    }
  }

  // The panel lies on the page area's left or right edge, is as tall as it, and is what the screen shows there.
  [SupportedOSPlatform("windows")]
  private static string ExpectOver(DocumentTabView view, Control panel, bool left, string step)
  {
    PixelRect area = RealInput.ScreenRect(Named<Control>(view, "PageArea"));
    PixelRect shown = RealInput.ScreenRect(panel);
    string place = string.Format(CultureInfo.InvariantCulture, "panel {0} on the sheet {1}, scaling {2:0.##}", shown, area, TopLevel.GetTopLevel(view)?.RenderScaling);
    int edge = left ? shown.X - area.X : shown.Right - area.Right;
    LiveSession.Expect(
      Math.Abs(edge) <= Tolerance && Math.Abs(shown.Y - area.Y) <= Tolerance && Math.Abs(shown.Height - area.Height) <= Tolerance,
      $"{step}: the flyout lies on the sheet's edge from top to bottom ({place}).");
    LiveSession.Expect(NativeDesktop.WindowAt(DragPoints.Center(shown)) == HandleOf(panel), $"{step}: the flyout is in front of the sheet.");
    return place;
  }

  // A point of the page that no flyout covers: the middle, between Pages at its left and Details at its right.
  private static PixelPoint FreePagePoint(DocumentTabView view)
  {
    PixelRect page = RealInput.ScreenRect(view.Page);
    return new PixelPoint(page.X + (page.Width * 2 / 5), page.Y + (page.Height / 2));
  }

  private static nint HandleOf(Control control) =>
    TopLevel.GetTopLevel(control)?.TryGetPlatformHandle()?.Handle ?? throw new LiveCheckFailedException($"{control.Name} is in no window.");

  private static T Named<T>(Control root, string name)
    where T : Control
  {
    try
    {
      return NamedControlFinder.Find<T>(root, name);
    }
    catch (InvalidOperationException ex)
    {
      throw new LiveCheckFailedException(ex.Message);
    }
  }

  private static async Task SettleAsync(CancellationToken ct)
  {
    Dispatcher.UIThread.RunJobs();
    await Task.Delay(SettleTime, ct);
    Dispatcher.UIThread.RunJobs();
  }

  private static async Task<string> LoadIdAsync(PdfPageView page, CancellationToken ct)
  {
    for (int i = 0; i < 100; i++)
    {
      if (await page.GetLoadIdAsync() is { } loadId)
      {
        return loadId;
      }

      await Task.Delay(100, ct);
    }

    throw new LiveCheckFailedException("The sheet reports no load id.");
  }
}