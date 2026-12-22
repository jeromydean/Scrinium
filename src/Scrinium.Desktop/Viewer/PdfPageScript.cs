using System.Text.Json;
using Scrinium.Client.Viewing;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// Builds the script calls <see cref="PdfPageView"/> sends to <c>viewer.js</c>. Every argument is
/// written with <see cref="JsonSerializer"/>, whose default encoder also escapes <c>&lt;</c>,
/// <c>&gt;</c>, <c>&amp;</c> and quotes, so no text can break out of its string. Every call is
/// prefixed with <c>void</c> so the script evaluates to <c>undefined</c>: most viewer functions are
/// async, and WebKitGTK's adapter throws "Unsupported result type" for a returned Promise (UI-7).
/// </summary>
public static class PdfPageScript
{
  /// <summary>Loads pdf.js from its module sources.</summary>
  /// <param name="librarySource">The text of <c>pdf.mjs</c>.</param>
  /// <param name="workerSource">The text of <c>pdf.worker.mjs</c>.</param>
  /// <exception cref="ArgumentNullException">A source is null.</exception>
  public static string LoadPdfJs(string librarySource, string workerSource)
  {
    ArgumentNullException.ThrowIfNull(librarySource);
    ArgumentNullException.ThrowIfNull(workerSource);
    return Call("loadPdfJs", librarySource, workerSource);
  }

  /// <summary>Draws the first page of a PDF.</summary>
  /// <param name="pdf">The PDF's bytes; sent as base64.</param>
  /// <exception cref="ArgumentNullException"><paramref name="pdf"/> is null.</exception>
  public static string ShowPage(byte[] pdf) => ShowPage(pdf, PageViewState.Default, 0);

  /// <summary>
  /// Shows the first page of a PDF the way <paramref name="view"/> says (UI-18): its size, rotation,
  /// marks and tint. <paramref name="sequence"/> comes back in the page's <c>info:</c> message, so an
  /// answer about an older page can be told apart.
  /// </summary>
  /// <param name="pdf">The PDF's bytes, passed as base64.</param>
  /// <param name="view">How to show it.</param>
  /// <param name="sequence">The number of this page load.</param>
  /// <exception cref="ArgumentNullException"><paramref name="pdf"/> or <paramref name="view"/> is null.</exception>
  public static string ShowPage(byte[] pdf, PageViewState view, int sequence)
  {
    ArgumentNullException.ThrowIfNull(pdf);
    ArgumentNullException.ThrowIfNull(view);
    return Prefix + "showPage(" + JsonSerializer.Serialize(Convert.ToBase64String(pdf)) + "," + SerializeView(view, sequence) + ");";
  }

  /// <summary>Changes how the shown page is drawn without loading it again (zoom, rotate, find, tint).</summary>
  /// <param name="view">How to show it.</param>
  /// <param name="sequence">The number of the shown page's load, as passed to <see cref="ShowPage(byte[], PageViewState, int)"/>.</param>
  /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
  public static string SetView(PageViewState view, int sequence)
  {
    ArgumentNullException.ThrowIfNull(view);
    return Prefix + "setView(" + SerializeView(view, sequence) + ");";
  }

  /// <summary>
  /// A script that evaluates to a JSON string describing the shown page (checks only): its text
  /// content, the marks, whether it is an OCR page, and the boxes of the canvas and text layer.
  /// </summary>
  public static string ReadDiagnostics() => "JSON.stringify(window.scrinium.diagnostics())";


  /// <summary>Shows a sentence in place of the page.</summary>
  /// <param name="text">The sentence, shown as plain text.</param>
  /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
  public static string ShowMessage(string text)
  {
    ArgumentNullException.ThrowIfNull(text);
    return Call("showMessage", text);
  }

  /// <summary>Empties the page area.</summary>
  public static string Clear() => Call("clear");

  /// <summary>
  /// Reads the id the page chose when it loaded (<c>window.scriniumLoadId</c>); unlike the other
  /// calls it evaluates to that string. Used to tell whether the page was loaded again (DOCK-1).
  /// </summary>
  public static string ReadLoadId() => "String(window.scriniumLoadId)";

  /// <summary>Answers a <see cref="PdfAssetRequest"/> with the file's bytes.</summary>
  /// <param name="id">The request's id.</param>
  /// <param name="data">The file's bytes; sent as base64.</param>
  /// <exception cref="ArgumentNullException"><paramref name="data"/> is null.</exception>
  public static string AssetLoaded(int id, byte[] data)
  {
    ArgumentNullException.ThrowIfNull(data);
    return CallWithId("assetLoaded", id, Convert.ToBase64String(data));
  }

  /// <summary>Answers a <see cref="PdfAssetRequest"/> that can't be served; pdf.js then goes without it.</summary>
  /// <param name="id">The request's id.</param>
  public static string AssetFailed(int id) => CallWithId("assetFailed", id);

  private const string Prefix = "void scrinium.";

  private static readonly JsonSerializerOptions ViewOptions = new(JsonSerializerDefaults.Web);

  private static string SerializeView(PageViewState view, int sequence) =>
    JsonSerializer.Serialize(
      new ViewMessage(
        view.Fit switch { ZoomFit.Width => "width", ZoomFit.Page => "page", _ => "none" },
        view.Percent,
        view.Rotation,
        view.Marks,
        view.ShowOcrText,
        sequence),
      ViewOptions);

  private sealed record ViewMessage(string Fit, int Percent, int Rotation, IReadOnlyList<string> Marks, bool ShowOcrText, int Seq);

  private static string Call(string function, params string[] arguments) =>
    Prefix + function + "(" + string.Join(",", arguments.Select(a => JsonSerializer.Serialize(a))) + ");";

  private static string CallWithId(string function, int id, params string[] arguments) =>
    Prefix + function + "(" + string.Join(",", arguments.Select(a => JsonSerializer.Serialize(a)).Prepend(JsonSerializer.Serialize(id))) + ");";
}