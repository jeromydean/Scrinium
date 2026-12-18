using System.Text.Json;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// Builds the script calls <see cref="PdfPageView"/> sends to <c>viewer.js</c>. Every argument is
/// written with <see cref="JsonSerializer"/>, whose default encoder also escapes <c>&lt;</c>,
/// <c>&gt;</c>, <c>&amp;</c> and quotes, so no text can break out of its string.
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
  public static string ShowPage(byte[] pdf)
  {
    ArgumentNullException.ThrowIfNull(pdf);
    return Call("showPage", Convert.ToBase64String(pdf));
  }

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

  private static string Call(string function, params string[] arguments) =>
    "scrinium." + function + "(" + string.Join(",", arguments.Select(a => JsonSerializer.Serialize(a))) + ");";
}