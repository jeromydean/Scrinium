using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Model.Core;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Docking;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// DOCK-1: a document's page (a real web view) survives docking. Opens two documents in the real
/// window, then switches tabs, splits, floats a tab into its own window, docks it back and closes the
/// other; after each step every shown page keeps the load id it got when it first loaded, no page
/// loaded twice, and (Windows) the screen shows text where each page is. On Windows the steps are real
/// mouse drags on the tabs, as a user does them; elsewhere they go through Dock's factory, because the
/// spike found drags don't dock under WSLg. UI-19 adds three steps from the tab's menu (a real right
/// click on Windows, the workspace's commands elsewhere): Move beside, Move to new window and Move to
/// main window, each checked the same way. Then logs the app's working set (web view processes
/// included) with 1 and with 10 documents open. UI-19a/UI-19b: during the split drag (Windows) the
/// drag guide shows its hot target and bordered drop area, captured in light and dark. Runs with
/// <c>--real-window</c> only.
/// </summary>
public sealed class DockingWebViewCheck : ILiveCheck
{
  /// <summary>
  /// Ten open documents may take at most this much memory, web view processes included. Raised by the
  /// user on 2026-12-22 from 1.5 GB (POC-1 review point 6) after measuring 2.2 GB (about 180 MB a page),
  /// and again on 2026-12-23 from 2.5 GB to 3 GB after measuring 2.65 GB at the end of POC-5 (ISSUE-16).
  /// </summary>
  public const long TenDocumentsLimit = 3072L * 1024 * 1024;

  private const int DocumentCount = 10;
  private const int MinimumDarkPixels = 40;
  private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(700);

  public string Name => "docking-webview";

  public string Description => "pages keep their load id through tab switch, split, float, dock back and close; working set with 1 and 10 documents";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    MainWindow window = session.Window;
    ScriniumDockFactory factory = window.DockFactory ?? throw new LiveCheckFailedException("The window has no dock.");
    DockWorkspaceSync sync = window.DockSync ?? throw new LiveCheckFailedException("The window has no dock.");
    DocumentWorkspaceViewModel workspace = session.ViewModel.Documents;
    bool mouse = OperatingSystem.IsWindows();
    session.Note(mouse ? "Steps: real mouse input (Windows)." : "Steps: Dock's factory (drags don't dock on this platform; see POC-1).");

    DocumentViewModel first = await OpenAndLoadAsync(session, session.Upload.BundleId, ct);
    long oneDocument = NativeDesktop.AppWorkingSet();
    session.Note("Working set with 1 document: " + Megabytes(oneDocument));

    LiveUpload secondUpload = await LiveUpload.CreateAsync(session.ApiClient, NewRunId(), TimeProvider.System, ct);
    DocumentViewModel second = await OpenAndLoadAsync(session, secondUpload.BundleId, ct);
    DocumentTab firstTab = TabOf(sync, first);
    DocumentTab secondTab = TabOf(sync, second);
    Dictionary<DocumentViewModel, string> loadIds = new()
    {
      [first] = await LoadIdAsync(firstTab),
      [second] = await LoadIdAsync(secondTab),
    };
    await ExpectSurvivedAsync(session, "docking-1-opened", sync, loadIds, ct);

    // Switch to the first document's tab.
    if (OperatingSystem.IsWindows())
    {
      await ClickAsync(Center(TabItem(firstTab)));
    }
    else
    {
      workspace.Activate(first);
    }

    await session.WaitForAsync(() => workspace.ActiveDocument == first && IsShown(firstTab), "the first document's tab to show", ct);
    await ExpectSurvivedAsync(session, "docking-2-switched", sync, loadIds, ct);

    // UI-20: the rail's Processing hides the dock and Escape brings it back; the pages stay loaded.
    Button railProcessing = session.Find<Button>("RailProcessing");
    if (OperatingSystem.IsWindows())
    {
      await ClickAsync(Center(railProcessing));
    }
    else
    {
      session.ViewModel.ShowProcessingCommand.Execute(null);
    }

    await session.WaitForAsync(() => session.ViewModel.IsProcessingShown && !IsShown(firstTab), "the Processing screen to hide the dock", ct);
    SaveCaptures(session, "docking-2a-processing");
    // A real key: the headless key input has no compositor on the real platform.
    if (OperatingSystem.IsWindows())
    {
      NativeDesktop.PressEscape();
    }
    else
    {
      session.ViewModel.LeaveProcessing();
    }

    await session.WaitForAsync(() => session.ViewModel.IsDockShown && IsShown(firstTab), "Escape to bring the dock back", ct);
    await ExpectSurvivedAsync(session, "docking-2b-back-from-processing", sync, loadIds, ct);

    // Split: the second document's tab to the right edge of the pane.
    if (OperatingSystem.IsWindows())
    {
      await DragAsync(Center(TabItem(secondTab)), DragPoints.RightEdge(ScreenRect(PaneOf(firstTab)), 24), () => CaptureDragGuideAsync(session, ct));
    }
    else
    {
      factory.SplitToDock(factory.Documents, secondTab, DockOperation.Right);
    }

    await session.WaitForAsync(() => secondTab.Owner != firstTab.Owner && IsShown(firstTab) && IsShown(secondTab), "the pane to split with both pages shown", ct);
    await ExpectSurvivedAsync(session, "docking-3-split", sync, loadIds, ct);

    // Float: the second document's tab out of the window.
    if (OperatingSystem.IsWindows())
    {
      Screen screen = window.Screens.ScreenFromWindow(window) ?? throw new LiveCheckFailedException("The window is on no screen.");
      PixelPoint outside = DragPoints.Outside(WindowRect(window), screen.WorkingArea, 160)
        ?? throw new LiveCheckFailedException("The window leaves no room on the screen to drop a tab outside it.");
      await DragAsync(Center(TabItem(secondTab)), outside);
    }
    else
    {
      factory.FloatDockable(secondTab);
    }

    await session.WaitForAsync(() => TopLevelOf(secondTab) is Window floating && floating != window && IsShown(secondTab), "the second document to float in its own window", ct);
    await ExpectSurvivedAsync(session, "docking-4-floated", sync, loadIds, ct);

    // Dock back: the floating tab onto the middle of the first document's pane.
    if (OperatingSystem.IsWindows())
    {
      await DragAsync(Center(TabItem(secondTab)), DragPoints.Center(ScreenRect(PaneOf(firstTab))));
    }
    else if (secondTab.Owner is IDock floatingDock && firstTab.Owner is IDock mainDock)
    {
      factory.MoveDockable(floatingDock, mainDock, secondTab, firstTab);
    }

    await session.WaitForAsync(() => TopLevelOf(secondTab) == window && secondTab.Owner == firstTab.Owner && IsShown(secondTab), "the second document to dock back beside the first", ct);
    await ExpectSurvivedAsync(session, "docking-5-docked-back", sync, loadIds, ct);

    // Close the first document: its web view goes, the second keeps its page.
    if (OperatingSystem.IsWindows())
    {
      await ClickAsync(Center(TabItem(firstTab)));
      await ClickAsync(Center(CloseButton(TabItem(firstTab))));
    }
    else
    {
      workspace.Close(first);
    }

    await session.WaitForAsync(() => !workspace.Documents.Contains(first), "the first document to close", ct);
    await session.WaitForAsync(() => IsShown(secondTab), "the second document to show after the first closed", ct);
    loadIds.Remove(first);
    await ExpectSurvivedAsync(session, "docking-6-closed", sync, loadIds, ct);

    // UI-19, from the tab's menu: Move beside (the search stays in the main pane).
    await ChooseFromTabMenuAsync(secondTab, TabMenuAction.MoveBeside, () => workspace.MoveBeside(second));
    await session.WaitForAsync(
      () => TopLevelOf(secondTab) == window && secondTab.Owner is IDock owner && !ReferenceEquals(owner, factory.Documents) && IsShown(secondTab),
      "the second document to move to a beside pane",
      ct);
    await ExpectSurvivedAsync(session, "docking-7-beside", sync, loadIds, ct);

    // Move to new window.
    await ChooseFromTabMenuAsync(secondTab, TabMenuAction.MoveToNewWindow, () => workspace.MoveToNewWindow(second));
    await session.WaitForAsync(() => TopLevelOf(secondTab) is Window floating && floating != window && IsShown(secondTab), "the second document to move to a new window", ct);
    await ExpectSurvivedAsync(session, "docking-8-new-window", sync, loadIds, ct);

    // Move to main window: back into the main pane.
    await ChooseFromTabMenuAsync(secondTab, TabMenuAction.MoveToMainWindow, () => workspace.MoveToMain(second));
    await session.WaitForAsync(
      () => TopLevelOf(secondTab) == window && ReferenceEquals(secondTab.Owner, factory.Documents) && IsShown(secondTab),
      "the second document to move back to the main window",
      ct);
    await ExpectSurvivedAsync(session, "docking-9-main-window", sync, loadIds, ct);

    // Memory with ten documents open, each page loaded.
    LiveUpload[] more = await Task.WhenAll(Enumerable.Range(0, DocumentCount - 1).Select(_ => LiveUpload.CreateAsync(session.ApiClient, NewRunId(), TimeProvider.System, ct)));
    foreach (LiveUpload upload in more)
    {
      await OpenAndLoadAsync(session, upload.BundleId, ct);
    }

    await Task.Delay(SettleTime, ct);
    LiveSession.Expect(workspace.Documents.Count == DocumentCount, $"{DocumentCount} documents are open (got {workspace.Documents.Count}).");
    long tenDocuments = NativeDesktop.AppWorkingSet();
    session.Note("Working set with 10 documents: " + Megabytes(tenDocuments));
    SaveCaptures(session, "docking-10-ten-documents");
    LiveSession.Expect(
      tenDocuments <= TenDocumentsLimit,
      $"Ten documents take {Megabytes(tenDocuments)}, over the {Megabytes(TenDocumentsLimit)} limit: ask the user about a limit on open documents (POC-1).");
  }

  private static async Task<DocumentViewModel> OpenAndLoadAsync(LiveSession session, Guid bundleId, CancellationToken ct)
  {
    DocumentWorkspaceViewModel workspace = session.ViewModel.Documents;
    DockWorkspaceSync sync = session.Window.DockSync ?? throw new LiveCheckFailedException("The window has no dock.");
    BundleSheets sheets = await session.ApiClient.GetBundleSheetsAsync(bundleId, ct);
    LiveSession.Expect(sheets.Sheets.Count > 0, $"Bundle {bundleId} has sheets.");
    await workspace.OpenAsync(bundleId, sheets.Sheets[0].SheetId);
    DocumentViewModel document = workspace.Documents.Single(d => d.BundleId == bundleId);
    await session.WaitForAsync(
      () => workspace.ActiveDocument == document && !document.IsLoading && sync.TabOf(document)?.CreatedView?.Page is { LoadCount: > 0 },
      $"document {sheets.DocumentNumber}'s page to load in its web view",
      ct);
    string? loadId = null;
    for (int i = 0; i < 100 && loadId is null; i++)
    {
      loadId = await (TabOf(sync, document).CreatedView?.Page.GetLoadIdAsync() ?? Task.FromResult<string?>(null));
      if (loadId is null)
      {
        await Task.Delay(100, ct);
      }
    }

    LiveSession.Expect(loadId is not null, $"Document {sheets.DocumentNumber}'s page reports a load id.");
    return document;
  }

  // Every open document loaded once; every shown page kept its load id and shows text on screen.
  private static async Task ExpectSurvivedAsync(
    LiveSession session,
    string step,
    DockWorkspaceSync sync,
    IReadOnlyDictionary<DocumentViewModel, string> loadIds,
    CancellationToken ct)
  {
    await Task.Delay(SettleTime, ct);
    Dispatcher.UIThread.RunJobs();
    Dictionary<DocumentTab, (byte[] Pixels, PixelRect Area)> shown = [];
    foreach ((DocumentViewModel document, string expected) in loadIds)
    {
      DocumentTab tab = TabOf(sync, document);
      PdfPageView page = tab.CreatedView?.Page ?? throw new LiveCheckFailedException($"{step}: {tab.Title} has no page view.");
      LiveSession.Expect(page.LoadCount == 1, $"{step}: {tab.Title}'s page loaded {page.LoadCount} times, not once.");
      if (!IsShown(tab))
      {
        continue;
      }

      string? loadId = await page.GetLoadIdAsync();
      LiveSession.Expect(loadId == expected, $"{step}: {tab.Title}'s page reloaded (load id {loadId ?? "none"}, was {expected}).");
      if (OperatingSystem.IsWindows())
      {
        PixelRect area = ScreenRect(page);
        shown[tab] = (NativeDesktop.CaptureScreen(area), area);
      }
    }

    foreach ((DocumentTab tab, (byte[] pixels, PixelRect area)) in shown)
    {
      int dark = ScreenPixels.DarkPixels(pixels, area.Width, new PixelRect(0, 0, area.Width, area.Height));
      LiveSession.Expect(dark >= MinimumDarkPixels, $"{step}: {tab.Title}'s page shows no text on screen ({dark} dark pixels).");
    }

    SaveCaptures(session, step);
    session.Note(string.Format(CultureInfo.InvariantCulture, "{0}: {1} page(s) shown, load ids kept.", step, shown.Count));
  }

  // One PNG per app window (the main window and any floating one), as the screen shows it.
  private static void SaveCaptures(LiveSession session, string step)
  {
    if (!OperatingSystem.IsWindows())
    {
      return;
    }

    Directory.CreateDirectory(session.OutputDirectory);
    IReadOnlyList<Window> windows = Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop ? desktop.Windows : [session.Window];
    for (int i = 0; i < windows.Count; i++)
    {
      PixelRect area = WindowRect(windows[i]);
      string path = Path.GetFullPath(Path.Combine(session.OutputDirectory, string.Format(CultureInfo.InvariantCulture, "{0}-w{1}.png", step, i)));
      ScreenPixels.SavePng(NativeDesktop.CaptureScreen(area), area.Size, path);
      session.Note("Screen capture: " + path);
    }
  }

  // UI-19a and UI-19b, with the tab held over the pane's right edge: the guide shows its targets, the
  // right one filled (hot) and its drop area bordered with the accent; the screen is captured in light
  // and dark while the button is still down.
  private static async Task CaptureDragGuideAsync(LiveSession session, CancellationToken ct)
  {
    Dispatcher.UIThread.RunJobs();
    List<Image> hot = AllVisuals().OfType<Image>()
      .Where(i => i.IsEffectivelyVisible && i.Classes.Contains(DockDropHighlight.HotClass))
      .ToList();
    LiveSession.Expect(hot.Count == 1, $"drag guide: one hot target is shown (got {hot.Count}).");
    LiveSession.Expect(hot[0].Name == "PART_RightSelector", $"drag guide: the right target is hot (got {hot[0].Name}).");
    LiveSession.Expect(
      AllVisuals().OfType<Border>().Any(b => b.IsEffectivelyVisible && b.Classes.Contains(DockDropHighlight.DropAreaClass) && b.Parent is Panel { Opacity: 1 }),
      "drag guide: the drop area is shown with its accent border.");
    ThemeVariant? requested = session.Window.RequestedThemeVariant;
    foreach (ThemeVariant variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
    {
      session.Window.RequestedThemeVariant = variant;
      await Task.Delay(SettleTime, ct);
      Dispatcher.UIThread.RunJobs();
      SaveCaptures(session, "docking-3-drag-guide-" + variant.ToString().ToLowerInvariant());
    }

    session.Window.RequestedThemeVariant = requested;
    await Task.Delay(SettleTime, ct);
    session.Note("drag guide: right target hot, drop area bordered; captured in light and dark.");
  }

  // The drag the spike used: a click on the tab first (Dock activates it), then press, move in steps,
  // release. A step given as whileHeld runs before the release.
  [System.Runtime.Versioning.SupportedOSPlatform("windows")]
  private static async Task DragAsync(PixelPoint from, PixelPoint to, Func<Task>? whileHeld = null)
  {
    await ClickAsync(from);
    NativeDesktop.LeftButton(true);
    await Task.Delay(300);
    foreach (PixelPoint point in DragPoints.Path(from, to, 60))
    {
      NativeDesktop.MoveMouse(point);
      await Task.Delay(40);
    }

    await Task.Delay(800);
    if (whileHeld is not null)
    {
      await whileHeld();
    }

    NativeDesktop.LeftButton(false);
    await Task.Delay(300);
  }

  [System.Runtime.Versioning.SupportedOSPlatform("windows")]
  private static async Task ClickAsync(PixelPoint point)
  {
    NativeDesktop.MoveMouse(point);
    await Task.Delay(300);
    NativeDesktop.LeftButton(true);
    await Task.Delay(100);
    NativeDesktop.LeftButton(false);
    await Task.Delay(500);
  }

  // A real right click on the tab, then a click on the menu entry (Windows); elsewhere the same command
  // through the workspace, as the entry runs it.
  private static async Task ChooseFromTabMenuAsync(DocumentTab tab, TabMenuAction action, Action command)
  {
    if (!OperatingSystem.IsWindows())
    {
      command();
      return;
    }

    DocumentTabStripItem item = TabItem(tab);
    NativeDesktop.MoveMouse(Center(item));
    await Task.Delay(300);
    NativeDesktop.RightButton(true);
    await Task.Delay(100);
    NativeDesktop.RightButton(false);
    await Task.Delay(500);
    DocumentTabMenu menu = item.GetVisualDescendants().OfType<Control>().Select(c => c.ContextMenu).OfType<DocumentTabMenu>().FirstOrDefault(m => m.IsOpen)
      ?? throw new LiveCheckFailedException($"{tab.Title}'s tab menu didn't open.");
    string name = new TabMenuEntry(action, string.Empty).Name;
    MenuItem entry = menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.Name == name)
      ?? throw new LiveCheckFailedException($"{tab.Title}'s tab menu has no {name}.");
    await ClickAsync(Center(entry));
  }

  private static DocumentTab TabOf(DockWorkspaceSync sync, DocumentViewModel document) =>
    sync.TabOf(document) ?? throw new LiveCheckFailedException($"{document.Title} has no tab.");

  private static async Task<string> LoadIdAsync(DocumentTab tab) =>
    await (tab.CreatedView?.Page.GetLoadIdAsync() ?? Task.FromResult<string?>(null))
      ?? throw new LiveCheckFailedException($"{tab.Title}'s page reports no load id.");

  private static TopLevel? TopLevelOf(DocumentTab tab) => tab.CreatedView is { } view ? TopLevel.GetTopLevel(view) : null;

  private static bool IsShown(DocumentTab tab) => tab.CreatedView is { IsEffectivelyVisible: true } view && TopLevel.GetTopLevel(view) is not null;

  private static IEnumerable<Visual> AllVisuals() =>
    (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows.SelectMany(w => w.GetVisualDescendants()) ?? [];

  private static DocumentTabStripItem TabItem(DocumentTab tab) =>
    AllVisuals().OfType<DocumentTabStripItem>().FirstOrDefault(t => ReferenceEquals(t.DataContext, tab))
      ?? throw new LiveCheckFailedException($"{tab.Title}'s tab is not shown.");

  private static Button CloseButton(DocumentTabStripItem tab) =>
    tab.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible)
      ?? throw new LiveCheckFailedException("The tab has no close button.");

  // The pane (document dock control) that shows the tab's page.
  private static DocumentControl PaneOf(DocumentTab tab) =>
    tab.CreatedView?.GetVisualAncestors().OfType<DocumentControl>().FirstOrDefault()
      ?? throw new LiveCheckFailedException($"{tab.Title}'s page is in no pane.");

  private static PixelPoint Center(Control control) => DragPoints.Center(ScreenRect(control));

  private static PixelRect ScreenRect(Control control)
  {
    double scaling = TopLevel.GetTopLevel(control)?.RenderScaling ?? throw new LiveCheckFailedException($"{control.GetType().Name} is not in a window.");
    return new PixelRect(control.PointToScreen(default), PixelSize.FromSize(control.Bounds.Size, scaling));
  }

  private static PixelRect WindowRect(Window window) =>
    new(window.PointToScreen(default), PixelSize.FromSize(window.ClientSize, window.RenderScaling));

  private static string NewRunId() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

  private static string Megabytes(long bytes) =>
    string.Format(CultureInfo.InvariantCulture, "{0:N0} MB", bytes / (1024.0 * 1024.0));
}