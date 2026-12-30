using Avalonia;
using Avalonia.Controls;
using Scrinium.Client.Viewing;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// Shows one PDF page with the bundled pdf.js in an <see cref="NativeWebView"/>. The web view is
/// created when the first page arrives, loads <c>Viewer/viewer.html</c> from the app's folder and
/// gets pdf.js's source and the page bytes through scripts (<see cref="PdfPageScript"/>), so the
/// web content never makes a request or sees the access token. pdf.js's optional files (decoders,
/// fonts, CMaps) are sent the same way when the page asks for them (<see cref="PdfAssetRequest"/>).
/// With <see cref="KeepAlive"/> the loaded page survives being moved to another parent or window
/// (DOCK-1): the docked tabs move it on every tab switch, split and float. <see cref="View"/> says how
/// the page is drawn (zoom, rotation, find's marks, the OCR tint; UI-18); changing it redraws the page
/// without loading it again, and the page reports back through <see cref="PageInfoReported"/>.
/// </summary>
public sealed class PdfPageView : Decorator
{
  /// <summary>Defines <see cref="Pdf"/>.</summary>
  public static readonly StyledProperty<byte[]?> PdfProperty =
    AvaloniaProperty.Register<PdfPageView, byte[]?>(nameof(Pdf));

  /// <summary>Defines <see cref="View"/>.</summary>
  public static readonly StyledProperty<PageViewState?> ViewProperty =
    AvaloniaProperty.Register<PdfPageView, PageViewState?>(nameof(View));

  private const string StartFailedMessage = "The page viewer could not start.";

  private static readonly string ViewerDirectory = Path.Combine(AppContext.BaseDirectory, "Viewer");

  private static readonly string PdfJsDirectory = Path.Combine(ViewerDirectory, "pdfjs");

  /// <summary>The page the viewer loads; only this page may be shown in the web view.</summary>
  public static readonly Uri ViewerUri = new(Path.Combine(ViewerDirectory, "viewer.html"));

  /// <summary>The text shown in place of the page when <see cref="WebViewFactory"/> gives no web view.</summary>
  public const string PlaceholderText = "The sheet is shown here.";

  private NativeWebView? _webView;
  private bool _placeholderShown;
  private bool _pdfJsRequested;
  private bool _ready;

  // The number of the last page load sent; an info message for an older one is dropped.
  private int _sequence;

  // KeepAlive: the open reparenting scope, so a detached web view keeps its native control until it
  // is attached again (or released); null before the first page load and after ReleaseAsync.
  private IAsyncDisposable? _reparenting;
  private bool _released;

  /// <summary>The PDF whose first page is shown; <c>null</c> empties the area.</summary>
  public byte[]? Pdf
  {
    get => GetValue(PdfProperty);
    set => SetValue(PdfProperty, value);
  }

  /// <summary>How the page is drawn; <c>null</c> for <see cref="PageViewState.Default"/> (the preview).</summary>
  public PageViewState? View
  {
    get => GetValue(ViewProperty);
    set => SetValue(ViewProperty, value);
  }

  /// <summary>
  /// Creates the web view when the first page arrives. Returning <c>null</c> shows
  /// <see cref="PlaceholderText"/> instead; the headless UI tests do that, because WebView2 can't
  /// start on their (non-STA) thread.
  /// </summary>
  public Func<NativeWebView?> WebViewFactory { get; set; } = () => new NativeWebView();

  /// <summary>
  /// <c>true</c> when the loaded page must survive moves between parents (DOCK-1). After the viewer
  /// page has loaded, a reparenting scope (<see cref="NativeWebView.BeginReparentingAsync"/>) is
  /// always open: each time the web view is attached again the old scope is disposed, which moves
  /// the native control to its new parent, and a new one opens. Without it, a web view that is
  /// detached and attached again destroys its native control and loads the page again.
  /// <see cref="ReleaseAsync"/> ends the scope, which frees the native control. Set it before the
  /// first page arrives.
  /// </summary>
  public bool KeepAlive { get; set; }

  /// <summary>How many times the viewer page has finished loading in the web view (diagnostics: 1 while it survives moves).</summary>
  public int LoadCount { get; private set; }

  /// <summary>Raised when a viewer key (see <see cref="ViewerKeys.FromBrowserKey"/>) is pressed while the web page has the keyboard focus.</summary>
  public event EventHandler<PageKeyEventArgs>? PageKeyPressed;

  /// <summary>Raised when the page is pressed with the mouse, a pen or a finger (UI-38): the window sees nothing of it, since the web view is a native control.</summary>
  public event EventHandler? PagePressed;

  /// <summary>Raised when the web page has drawn the current page (its zoom level, text layer and OCR font).</summary>
  public event EventHandler<PageInfoEventArgs>? PageInfoReported;

  /// <summary>
  /// Reads what the web page knows about the shown page (<see cref="PdfPageScript.ReadDiagnostics"/>,
  /// for checks): a JSON string, or <c>null</c> without a web view or before the page has loaded.
  /// </summary>
  public async Task<string?> GetDiagnosticsAsync()
  {
    if (_webView is null || LoadCount == 0)
    {
      return null;
    }

    return await _webView.InvokeScript(PdfPageScript.ReadDiagnostics());
  }

  /// <summary>
  /// Reads the id <c>viewer.js</c> chose when the page loaded (<c>window.scriniumLoadId</c>), so a
  /// check can tell whether the page was loaded again. <c>null</c> without a web view or before the
  /// page has loaded.
  /// </summary>
  public async Task<string?> GetLoadIdAsync()
  {
    if (_webView is null || LoadCount == 0)
    {
      return null;
    }

    return await _webView.InvokeScript(PdfPageScript.ReadLoadId());
  }

  /// <summary>
  /// Ends <see cref="KeepAlive"/>'s reparenting scope: call it when the page's document is closed,
  /// while the view is detached, so the native web view is freed. Nothing happens without a scope.
  /// </summary>
  public async Task ReleaseAsync()
  {
    _released = true;
    if (_reparenting is { } scope)
    {
      _reparenting = null;
      await scope.DisposeAsync();
    }
  }
  /// <summary><c>true</c> when the web view may navigate to <paramref name="uri"/>: only the viewer page.</summary>
  public static bool IsAllowedNavigation(Uri? uri) =>
    uri is not null
    && (uri.AbsoluteUri == "about:blank"
      || (uri.IsFile && string.Equals(uri.LocalPath, ViewerUri.LocalPath, StringComparison.OrdinalIgnoreCase)));

  protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
  {
    base.OnPropertyChanged(change);
    if (change.Property == PdfProperty)
    {
      if (Pdf is not null)
      {
        EnsureWebView();
      }

      _ = ApplyPdfAsync();
    }
    else if (change.Property == ViewProperty && _ready && _webView is not null && Pdf is not null)
    {
      _ = _webView.InvokeScript(PdfPageScript.SetView(View ?? PageViewState.Default, _sequence));
    }
  }

  private void EnsureWebView()
  {
    if (_webView is not null || _placeholderShown)
    {
      return;
    }

    if (WebViewFactory() is not { } webView)
    {
      _placeholderShown = true;
      Child = new TextBlock
      {
        Name = "PagePlaceholder",
        Text = PlaceholderText,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Opacity = 0.6,
      };
      return;
    }

    webView.EnvironmentRequested += OnEnvironmentRequested;
    webView.NavigationStarted += OnNavigationStarted;
    webView.NavigationCompleted += OnNavigationCompleted;
    webView.NewWindowRequested += OnNewWindowRequested;
    webView.WebMessageReceived += OnWebMessageReceived;
    webView.AttachedToVisualTree += OnWebViewAttached;
    _webView = webView;
    Child = webView;
    webView.Navigate(ViewerUri);
  }

  private static void OnEnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
  {
#if DEBUG
    e.EnableDevTools = true;
#else
    e.EnableDevTools = false;
#endif
  }

  // PDFs are untrusted: links and scripts in them must not take the web view anywhere else.
  private static void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
  {
    if (!IsAllowedNavigation(e.Request))
    {
      e.Cancel = true;
    }
  }

  private static void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
  {
    e.Handled = true;
  }

  // async void: an event handler. Renews the reparenting scope: disposing the old one moves the
  // native control to the web view's new parent.
  private async void OnWebViewAttached(object? sender, VisualTreeAttachmentEventArgs e)
  {
    if (!KeepAlive || _released || _webView is null || _reparenting is not { } previous)
    {
      return;
    }

    _reparenting = null;
    await previous.DisposeAsync();
    if (!_released && _reparenting is null)
    {
      _reparenting = _webView.BeginReparentingAsync();
    }
  }

  // async void: an event handler.
  private async void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
  {
    if (_webView is null || !e.IsSuccess || e.Request is not { IsFile: true } request || !IsAllowedNavigation(request))
    {
      return;
    }

    // Counted before the check below, so a page loaded again (which must not happen) shows up.
    LoadCount++;
    if (KeepAlive && !_released && _reparenting is null)
    {
      _reparenting = _webView.BeginReparentingAsync();
    }

    if (_pdfJsRequested)
    {
      return;
    }

    _pdfJsRequested = true;
    string script;
    try
    {
      string library = await File.ReadAllTextAsync(Path.Combine(PdfJsDirectory, "pdf.mjs"));
      string worker = await File.ReadAllTextAsync(Path.Combine(PdfJsDirectory, "pdf.worker.mjs"));
      script = PdfPageScript.LoadPdfJs(library, worker);
    }
    catch (IOException)
    {
      script = PdfPageScript.ShowMessage(StartFailedMessage);
    }
    catch (UnauthorizedAccessException)
    {
      script = PdfPageScript.ShowMessage(StartFailedMessage);
    }

    await _webView.InvokeScript(script);
  }

  private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
  {
    ReceiveMessage(e.Body ?? string.Empty);
  }

  /// <summary>Handles one of <c>viewer.js</c>'s messages (public for the headless tests, which have no web view).</summary>
  /// <param name="body">The message; an unknown one is ignored.</param>
  public void ReceiveMessage(string body)
  {
    ArgumentNullException.ThrowIfNull(body);
    if (body == "ready")
    {
      _ready = true;
      _ = ApplyPdfAsync();
    }
    else if (body.StartsWith("key:", StringComparison.Ordinal))
    {
      PageKeyPressed?.Invoke(this, new PageKeyEventArgs(body["key:".Length..]));
    }
    else if (body == "pointer")
    {
      PagePressed?.Invoke(this, EventArgs.Empty);
    }
    else if (PageInfoMessage.TryParse(body, out int sequence, out PageInfo info))
    {
      if (sequence == _sequence)
      {
        PageInfoReported?.Invoke(this, new PageInfoEventArgs(info));
      }
    }
    else if (PdfAssetRequest.TryReadId(body, out int id))
    {
      _ = AnswerAssetAsync(id, PdfAssetRequest.Parse(body));
    }
  }

  /// <summary>
  /// Reads the file a <see cref="PdfAssetRequest"/> names under <paramref name="pdfJsDirectory"/>.
  /// Returns <c>null</c> when it is missing, unreadable or over <see cref="PdfAssetRequest.MaxBytes"/>.
  /// </summary>
  /// <param name="pdfJsDirectory">The <c>Viewer/pdfjs</c> folder.</param>
  /// <param name="request">The checked request.</param>
  /// <param name="cancellationToken">Cancels the read.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static async Task<byte[]?> ReadAssetAsync(string pdfJsDirectory, PdfAssetRequest request, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(pdfJsDirectory);
    ArgumentNullException.ThrowIfNull(request);
    string path = request.GetPath(pdfJsDirectory);
    try
    {
      FileInfo file = new(path);
      if (!file.Exists || file.Length > PdfAssetRequest.MaxBytes)
      {
        return null;
      }

      return await File.ReadAllBytesAsync(path, cancellationToken);
    }
    catch (IOException)
    {
      return null;
    }
    catch (UnauthorizedAccessException)
    {
      return null;
    }
  }

  private async Task AnswerAssetAsync(int id, PdfAssetRequest? request)
  {
    byte[]? data = request is null ? null : await ReadAssetAsync(PdfJsDirectory, request, CancellationToken.None);
    if (_webView is not null)
    {
      await _webView.InvokeScript(data is null ? PdfPageScript.AssetFailed(id) : PdfPageScript.AssetLoaded(id, data));
    }
  }

  private async Task ApplyPdfAsync()
  {
    if (!_ready || _webView is null)
    {
      return;
    }

    byte[]? pdf = Pdf;
    _sequence++;
    await _webView.InvokeScript(pdf is null ? PdfPageScript.Clear() : PdfPageScript.ShowPage(pdf, View ?? PageViewState.Default, _sequence));
  }
}