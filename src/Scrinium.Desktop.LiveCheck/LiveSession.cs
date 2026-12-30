using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client;
using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// What a live check works with: the real <see cref="MainWindow"/> (headless, signed in), its view
/// model, the API client and the uploaded document, plus helpers for real input, waiting and
/// screenshots. Use it from the UI thread only.
/// </summary>
public sealed class LiveSession
{
  /// <summary>How long <see cref="WaitForAsync"/> waits by default (real network).</summary>
  public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(20);

  private static readonly TimeSpan WaitStep = TimeSpan.FromMilliseconds(50);

  // How far into a result row DoubleClick clicks: past the check box, on the thumbnail.
  private const double RowClickOffset = 80;

  // A few frames are enough for a control that is still moving; one that is covered never gets there.
  private const int MaxSettleFrames = 20;

  private readonly TimeProvider _timeProvider;
  private readonly TextWriter _log;

  /// <param name="window">The shown, signed-in window.</param>
  /// <param name="viewModel">The window's view model.</param>
  /// <param name="apiClient">The signed-in API client.</param>
  /// <param name="upload">The document uploaded for this run.</param>
  /// <param name="outputDirectory">Where screenshots go.</param>
  /// <param name="timeProvider">The clock used for waiting.</param>
  /// <param name="log">Where notes and screenshot paths are written.</param>
  public LiveSession(
    MainWindow window,
    MainWindowViewModel viewModel,
    IScriniumApiClient apiClient,
    LiveUpload upload,
    string outputDirectory,
    TimeProvider timeProvider,
    TextWriter log)
  {
    ArgumentNullException.ThrowIfNull(window);
    ArgumentNullException.ThrowIfNull(viewModel);
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(upload);
    ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(log);
    Window = window;
    ViewModel = viewModel;
    ApiClient = apiClient;
    Upload = upload;
    OutputDirectory = outputDirectory;
    _timeProvider = timeProvider;
    _log = log;
  }

  /// <summary>
  /// Returns a session for another window (a second user's, ADMIN-1) that writes its notes and
  /// screenshots where this one does.
  /// </summary>
  /// <param name="window">The other shown, signed-in window.</param>
  /// <param name="viewModel">Its view model.</param>
  /// <param name="apiClient">Its signed-in API client.</param>
  /// <param name="upload">The document uploaded for it.</param>
  public LiveSession For(MainWindow window, MainWindowViewModel viewModel, IScriniumApiClient apiClient, LiveUpload upload) =>
    new(window, viewModel, apiClient, upload, OutputDirectory, _timeProvider, _log);

  /// <summary>The real main window.</summary>
  public MainWindow Window { get; }

  /// <summary>The window's view model.</summary>
  public MainWindowViewModel ViewModel { get; }

  /// <summary>The signed-in API client, for reading what the server holds.</summary>
  public IScriniumApiClient ApiClient { get; }

  /// <summary>The document uploaded for this run.</summary>
  public LiveUpload Upload { get; }

  /// <summary>Where screenshots go.</summary>
  public string OutputDirectory { get; }

  /// <summary>The tokens the run started with and the store holding the current ones, or <c>null</c> when not given.</summary>
  public LiveTokens? Tokens { get; init; }

  /// <summary>
  /// A second dev user, signed in on their own API client (SEC-1), or <c>null</c> when no witness token was given.
  /// </summary>
  public LiveWitness? Witness { get; init; }

  /// <summary>
  /// Builds a new client of its own, signed out, on the given preferences file, for a check that opens another window
  /// (UI-30), or <c>null</c> when not given. The caller disposes the provider.
  /// </summary>
  public Func<string, ServiceProvider>? NewClientServices { get; init; }

  /// <summary>The preferences file the run's windows use (UI-30), under the temp folder; <c>null</c> when not given.</summary>
  public string? PreferencesFilePath { get; init; }

  /// <summary>The current time from the session's clock.</summary>
  public DateTimeOffset UtcNow => _timeProvider.GetUtcNow();

  /// <summary>The clock the run waits with; its local time zone is the PC's.</summary>
  public TimeProvider Clock => _timeProvider;

  /// <summary>Fails the check with <paramref name="message"/> unless <paramref name="condition"/> holds.</summary>
  /// <exception cref="LiveCheckFailedException"><paramref name="condition"/> is <c>false</c>.</exception>
  public static void Expect(bool condition, string message)
  {
    if (!condition)
    {
      throw new LiveCheckFailedException(message);
    }
  }

  /// <summary>Writes a note under the current check.</summary>
  public void Note(string message) => _log.WriteLine("        " + message);

  /// <summary>Finds a named control of the window, in whichever of its views it is (UI-16).</summary>
  /// <exception cref="LiveCheckFailedException">There is no such control, or more than one.</exception>
  public T Find<T>(string name)
    where T : Control
  {
    try
    {
      return NamedControlFinder.Find<T>(Window, name);
    }
    catch (InvalidOperationException ex)
    {
      throw new LiveCheckFailedException("The window: " + ex.Message);
    }
  }

  /// <summary>
  /// The page the toolbar shows, written as <see cref="DocumentViewModel.DescribePage"/> writes it ("Page 2 of 5"),
  /// read from the page box and the page count beside it (UI-18).
  /// </summary>
  public string ShownPage()
  {
    string box = (Find<TextBox>("PageBox").Text ?? string.Empty).Trim();
    string count = (Find<TextBlock>("PageCountText").Text ?? string.Empty).TrimStart('/', ' ');
    return string.Format(CultureInfo.InvariantCulture, "Sheet {0} of {1}", box, count);
  }

  /// <summary>A real key press (down and up) with <paramref name="modifiers"/> held, e.g. Ctrl+K.</summary>
  public void PressKey(Key key, PhysicalKey physicalKey, RawInputModifiers modifiers, string? text)
  {
    Window.KeyPress(key, modifiers, physicalKey, text);
    Window.KeyRelease(key, modifiers, physicalKey, text);
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>A real mouse click in the middle of the control, after pending layout has run.</summary>
  public void Click(Control control)
  {
    Point center = CenterOf(control);
    Window.MouseDown(center, MouseButton.Left);
    Window.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>
  /// Two real clicks on the same spot, close enough together for a double-click. The spot is near the
  /// control's left edge: a result row's first click opens the preview (UI-17), which narrows the
  /// results column, so the row's centre can end up under the preview while its left part stays put.
  /// It is 80 px in, on the row's thumbnail: the row's first 40 px hold its check box (UI-26, POC-5).
  /// </summary>
  public void DoubleClick(Control control)
  {
    ArgumentNullException.ThrowIfNull(control);
    Point center = SettledPoint(control, Window, () => new Point(Math.Min(RowClickOffset, control.Bounds.Width / 2), control.Bounds.Height / 2));
    Window.MouseDown(center, MouseButton.Left);
    Window.MouseUp(center, MouseButton.Left);
    Window.MouseDown(center, MouseButton.Left);
    Window.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>A real key press (down and up) on the focused control.</summary>
  public void PressKey(Key key, PhysicalKey physicalKey)
  {
    Window.KeyPress(key, RawInputModifiers.None, physicalKey, null);
    Window.KeyRelease(key, RawInputModifiers.None, physicalKey, null);
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>
  /// A real key press (down and up) in another window, e.g. a dialog. When the key down closes the window (Esc), the
  /// key up is not sent: the closed window can't take it.
  /// </summary>
  public static void PressKeyIn(Window window, Key key, PhysicalKey physicalKey)
  {
    ArgumentNullException.ThrowIfNull(window);
    bool closed = false;
    void OnClosed(object? sender, EventArgs e) => closed = true;
    window.Closed += OnClosed;
    try
    {
      window.KeyPress(key, RawInputModifiers.None, physicalKey, null);
      Dispatcher.UIThread.RunJobs();
      if (!closed)
      {
        window.KeyRelease(key, RawInputModifiers.None, physicalKey, null);
      }
    }
    finally
    {
      window.Closed -= OnClosed;
    }

    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>Types text into the focused control.</summary>
  public void TypeText(string text)
  {
    Window.KeyTextInput(text);
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>Lets the UI thread run until <paramref name="condition"/> holds, for at most <see cref="DefaultWait"/>.</summary>
  /// <exception cref="LiveCheckFailedException">The condition did not hold in time.</exception>
  public async Task WaitForAsync(Func<bool> condition, string what, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(condition);
    DateTimeOffset deadline = _timeProvider.GetUtcNow() + DefaultWait;
    while (!condition() && _timeProvider.GetUtcNow() < deadline)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Delay(WaitStep, _timeProvider, ct);
    }

    Dispatcher.UIThread.RunJobs();
    Expect(condition(), string.Format(CultureInfo.InvariantCulture, "Timed out after {0} s waiting for: {1}.", DefaultWait.TotalSeconds, what));
  }

  /// <summary>Renders the window and writes <c>&lt;name&gt;.png</c> to <see cref="OutputDirectory"/>.</summary>
  /// <returns>The PNG's full path.</returns>
  public string SaveScreenshot(string name) => SaveScreenshotOf(Window, name);

  /// <summary>Renders <paramref name="window"/> (e.g. a dialog) and writes <c>&lt;name&gt;.png</c> to <see cref="OutputDirectory"/>.</summary>
  /// <returns>The PNG's full path.</returns>
  public string SaveScreenshotOf(Window window, string name)
  {
    ArgumentNullException.ThrowIfNull(window);
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    Dispatcher.UIThread.RunJobs();
    using (WriteableBitmap frame = window.CaptureRenderedFrame()
      ?? throw new LiveCheckFailedException("The window rendered no frame."))
    {
      Directory.CreateDirectory(OutputDirectory);
      string path = Path.GetFullPath(Path.Combine(OutputDirectory, name + ".png"));
      frame.Save(path, PngBitmapEncoderOptions.Default);
      Note("Screenshot: " + path);
      return path;
    }
  }

  /// <summary>The document in the active tab (DOCK-1).</summary>
  /// <exception cref="LiveCheckFailedException">The search tab is active.</exception>
  public DocumentViewModel ActiveDocument =>
    ViewModel.Documents.ActiveDocument ?? throw new LiveCheckFailedException("No document tab is active.");

  /// <summary>Closes the document tabs, empties the results and the filters, and puts the pins back to a first start's (UI-38: only Pages is pinned), so the next check starts the same way.</summary>
  public void Reset()
  {
    ViewModel.Documents.CloseAll();
    ViewModel.Search.Clear();
    ViewModel.Search.Filters.Clear();
    ViewModel.PreferencesService.Update(p => p with
    {
      InspectorPinned = LocalPreferences.Default.InspectorPinned,
      PageStripPinned = LocalPreferences.Default.PageStripPinned,
    });
    ViewModel.CloseFlyouts();
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>Opens the filters over the window (UI-44) with a click on their button; they stay open until a click elsewhere.</summary>
  public void OpenFilters() => ToggleFilters(open: true);

  /// <summary>Closes the filters with a click on their button, for a check that goes on to the results under them.</summary>
  public void CloseFilters() => ToggleFilters(open: false);

  private void ToggleFilters(bool open)
  {
    if (ViewModel.Search.Filters.Panel.IsOpen != open)
    {
      Click(Find<Control>("FiltersButton"));
    }
  }

  /// <summary>Docks the active document's Details (UI-38), for a check that uses the inspector and the page in turn. <see cref="Reset"/> undoes it.</summary>
  /// <exception cref="LiveCheckFailedException">The search tab is active.</exception>
  public void PinDetails() => Pin(ActiveDocument.DetailsPanel);

  private static void Pin(SidePanelState panel)
  {
    if (!panel.IsPinned)
    {
      panel.TogglePin();
    }
    else if (!panel.IsOpen)
    {
      panel.Toggle();
    }

    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>Types the run id into the search box, presses Enter and waits for the upload's one result row (one per bundle).</summary>
  /// <exception cref="LiveCheckFailedException">The results don't arrive or don't match.</exception>
  public Task SearchForUploadAsync(CancellationToken ct) => SearchForAsync(Upload, ct);

  /// <summary>
  /// Types <paramref name="upload"/>'s run id into the search box, presses Enter and waits for its one
  /// result row (one per bundle), searching again until the document is indexed. Use this for a document other than <see cref="Upload"/> (CONV-1c).
  /// </summary>
  /// <exception cref="LiveCheckFailedException">The results don't arrive or don't match.</exception>
  public async Task SearchForAsync(LiveUpload upload, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(upload);
    await SearchUntilAsync(upload.RunId, () => ViewModel.Search.Results.Count == 1, "one result for the run id", ct);
  }

  /// <summary>
  /// Types <paramref name="query"/> into the search box and presses Enter, again every second until
  /// <paramref name="condition"/> holds: the Worker indexes new and changed documents through the outbox, so one search
  /// can come too early (TEST-11). Gives up after <see cref="LiveUpload.IndexTimeout"/>.
  /// </summary>
  /// <param name="query">The search text.</param>
  /// <param name="condition">Checked after each search has answered.</param>
  /// <param name="what">What is waited for, for the failure message.</param>
  /// <param name="ct">Cancels the wait.</param>
  /// <exception cref="LiveCheckFailedException">The condition doesn't hold in time, or a search doesn't answer.</exception>
  public async Task SearchUntilAsync(string query, Func<bool> condition, string what, CancellationToken ct)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(query);
    ArgumentNullException.ThrowIfNull(condition);
    TextBox searchBox = Find<TextBox>("SearchBox");
    DateTimeOffset deadline = _timeProvider.GetUtcNow() + LiveUpload.IndexTimeout;
    while (true)
    {
      Click(searchBox);
      searchBox.Clear();
      TypeText(query);
      PressKey(Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => !ViewModel.Search.IsSearching, "the search to answer", ct);
      if (condition() || _timeProvider.GetUtcNow() > deadline)
      {
        break;
      }

      await Task.Delay(TimeSpan.FromSeconds(1), _timeProvider, ct);
    }

    Expect(condition(), string.Format(CultureInfo.InvariantCulture, "Timed out after {0} s waiting for: {1}.", LiveUpload.IndexTimeout.TotalSeconds, what));
  }

  /// <summary>Searches for the upload, double-clicks its bundle's row and waits for the first page.</summary>
  /// <exception cref="LiveCheckFailedException">The document tab doesn't open or the page doesn't load.</exception>
  public Task OpenUploadAsync(CancellationToken ct) => OpenAsync(Upload, ct);

  /// <summary>
  /// Searches for <paramref name="upload"/>, double-clicks its bundle's row and waits for the first page.
  /// Use this for a document other than <see cref="Upload"/> (CONV-1c).
  /// </summary>
  /// <exception cref="LiveCheckFailedException">The document tab doesn't open or the page doesn't load.</exception>
  public async Task OpenAsync(LiveUpload upload, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(upload);
    await SearchForAsync(upload, ct);
    // Since ARCH-2 a bundle's id is its own, not its first sheet's: match the row by bundle.
    int row = ViewModel.Search.Results.ToList().FindIndex(r => r.BundleId == upload.BundleId);
    Expect(row >= 0, "The results don't include the upload's bundle.");
    ListBox results = Find<ListBox>("ResultsList");
    Dispatcher.UIThread.RunJobs();
    Control rowControl = results.ContainerFromIndex(row)
      ?? throw new LiveCheckFailedException($"Result row {row} is not shown.");
    DoubleClick(rowControl);
    await WaitForAsync(
      () => ViewModel.Documents.ActiveDocument is { IsLoading: false } document
        && document.BundleId == upload.BundleId
        && document.PageCount == upload.SheetCount,
      "the upload's tab to show its first page",
      ct);
  }

  /// <summary>
  /// A real mouse click in the middle of a control shown in a popup, sent to the popup's own top level. Scrolls to it
  /// first: with many tags (the sample set) a picker's entry can be below its visible part.
  /// </summary>
  /// <exception cref="LiveCheckFailedException">The control isn't shown in a popup.</exception>
  public static void ClickInPopup(Control control)
  {
    ArgumentNullException.ThrowIfNull(control);
    Dispatcher.UIThread.RunJobs();
    control.BringIntoView();
    Dispatcher.UIThread.RunJobs();
    TopLevel popup = TopLevel.GetTopLevel(control) ?? throw new LiveCheckFailedException($"{control.Name ?? control.GetType().Name} isn't shown.");
    Point center = SettledPoint(control, popup);
    popup.MouseDown(center, MouseButton.Left);
    popup.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>Clicks a text box shown in a popup and types <paramref name="text"/> into it.</summary>
  /// <exception cref="LiveCheckFailedException">The text box isn't shown in a popup.</exception>
  public static void TypeInPopup(TextBox box, string text)
  {
    ArgumentNullException.ThrowIfNull(box);
    ClickInPopup(box);
    TopLevel popup = TopLevel.GetTopLevel(box) ?? throw new LiveCheckFailedException($"{box.Name} isn't shown.");
    popup.KeyTextInput(text);
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>
  /// Returns the controls of type <typeparamref name="T"/> shown in the popup named <paramref name="popupName"/>: none
  /// while it is closed (a closed popup keeps its child).
  /// </summary>
  /// <exception cref="LiveCheckFailedException">There is no such popup.</exception>
  public IReadOnlyList<T> InPopup<T>(string popupName)
    where T : Control
  {
    Dispatcher.UIThread.RunJobs();
    Avalonia.Controls.Primitives.Popup popup = Find<Avalonia.Controls.Primitives.Popup>(popupName);
    return popup.IsOpen
      ? [.. (popup.Child?.GetVisualDescendants() ?? []).OfType<T>().Where(c => c.IsEffectivelyVisible && TopLevel.GetTopLevel(c) is not null)]
      : [];
  }

  /// <summary>Moves the real mouse pointer onto the middle of the control (e.g. to open its tooltip).</summary>
  public void Hover(Control control)
  {
    Window.MouseMove(CenterOf(control));
    Dispatcher.UIThread.RunJobs();
  }

  /// <summary>
  /// Where to click <paramref name="control"/> in <paramref name="window"/>: <paramref name="within"/> (its centre when
  /// <c>null</c>), once the control has stopped moving and is what a click there meets. A click goes to what was drawn
  /// last, and an answer that arrives late can still move controls. A control that something covers, or that is disabled,
  /// never gets there; its place is returned all the same, so the click meets what a person's would.
  /// </summary>
  /// <exception cref="LiveCheckFailedException">The control isn't in the window.</exception>
  public static Point SettledPoint(Control control, TopLevel window, Func<Point>? within = null)
  {
    ArgumentNullException.ThrowIfNull(control);
    ArgumentNullException.ThrowIfNull(window);
    Point? previous = null;
    for (int frame = 0; ; frame++)
    {
      Dispatcher.UIThread.RunJobs();
      AvaloniaHeadlessPlatform.ForceRenderTimerTick();
      Dispatcher.UIThread.RunJobs();
      Point point = control.TranslatePoint(within?.Invoke() ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
        ?? throw new LiveCheckFailedException($"{control.Name ?? control.GetType().Name} is not in the window.");
      Visual? met = window.InputHitTest(point) as Visual;
      if (frame < MaxSettleFrames && met?.FindAncestorOfType<ToolTip>(includeSelf: true) is not null)
      {
        // The mouse still rests where it clicked last, and what came under it since shows its tooltip there. A person's
        // mouse has to move to get to the control, which closes it.
        window.MouseMove(default);
        continue;
      }

      bool isMet = met is not null && (met == control || control.IsVisualAncestorOf(met));
      if ((isMet && point == previous) || frame == MaxSettleFrames)
      {
        return point;
      }

      previous = point;
    }
  }

  private Point CenterOf(Control control) => SettledPoint(control, Window);
}