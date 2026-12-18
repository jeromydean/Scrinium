using Avalonia;
using Avalonia.Controls;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// Shows one PDF page with the bundled pdf.js in an <see cref="NativeWebView"/>. The web view is
/// created when the first page arrives, loads <c>Viewer/viewer.html</c> from the app's folder and
/// gets pdf.js's source and the page bytes through scripts (<see cref="PdfPageScript"/>), so the
/// web content never makes a request or sees the access token. pdf.js's optional files (decoders,
/// fonts, CMaps) are sent the same way when the page asks for them (<see cref="PdfAssetRequest"/>).
/// </summary>
public sealed class PdfPageView : Decorator
{
  /// <summary>Defines <see cref="Pdf"/>.</summary>
  public static readonly StyledProperty<byte[]?> PdfProperty =
    AvaloniaProperty.Register<PdfPageView, byte[]?>(nameof(Pdf));

  private const string StartFailedMessage = "The page viewer could not start.";

  private static readonly string ViewerDirectory = Path.Combine(AppContext.BaseDirectory, "Viewer");

  private static readonly string PdfJsDirectory = Path.Combine(ViewerDirectory, "pdfjs");

  /// <summary>The page the viewer loads; only this page may be shown in the web view.</summary>
  public static readonly Uri ViewerUri = new(Path.Combine(ViewerDirectory, "viewer.html"));

  /// <summary>The text shown in place of the page when <see cref="WebViewFactory"/> gives no web view.</summary>
  public const string PlaceholderText = "The page is shown here.";

  private NativeWebView? _webView;
  private bool _placeholderShown;
  private bool _pdfJsRequested;
  private bool _ready;

  /// <summary>The PDF whose first page is shown; <c>null</c> empties the area.</summary>
  public byte[]? Pdf
  {
    get => GetValue(PdfProperty);
    set => SetValue(PdfProperty, value);
  }

  /// <summary>
  /// Creates the web view when the first page arrives. Returning <c>null</c> shows
  /// <see cref="PlaceholderText"/> instead; the headless UI tests do that, because WebView2 can't
  /// start on their (non-STA) thread.
  /// </summary>
  public Func<NativeWebView?> WebViewFactory { get; set; } = () => new NativeWebView();

  /// <summary>Raised when a navigation key is pressed while the web page has the keyboard focus.</summary>
  public event EventHandler<PageKeyEventArgs>? PageKeyPressed;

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

  // async void: an event handler.
  private async void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
  {
    if (_pdfJsRequested || _webView is null || !e.IsSuccess || e.Request is not { IsFile: true } request || !IsAllowedNavigation(request))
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
    string body = e.Body ?? string.Empty;
    if (body == "ready")
    {
      _ready = true;
      _ = ApplyPdfAsync();
    }
    else if (body.StartsWith("key:", StringComparison.Ordinal))
    {
      PageKeyPressed?.Invoke(this, new PageKeyEventArgs(body["key:".Length..]));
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
    await _webView.InvokeScript(pdf is null ? PdfPageScript.Clear() : PdfPageScript.ShowPage(pdf));
  }
}