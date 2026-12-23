using System.Text.Json;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// What <c>viewer.js</c>'s <c>diagnostics()</c> says the page shows (UI-18, VIEW-2): its load id, the text of its text
/// layer, how many find marks it draws, whether the page is an OCR page and is tinted, its rotation and zoom, how many
/// text spans there are and how many of them sit over the drawn page, whether a draw is still running, the fit and
/// whether the page is wider than the pane (UI-18a).
/// </summary>
/// <param name="LoadId">The id the page chose when it loaded.</param>
/// <param name="Text">The page's text, or <c>null</c> before the text layer is read.</param>
/// <param name="Marks">How many find marks are drawn.</param>
/// <param name="IsOcr">The page's text layer is Scrinium's OCR layer.</param>
/// <param name="Tinted">The OCR text is shown tinted.</param>
/// <param name="Rotation">The user's rotation in degrees, as last drawn (0 before the first draw).</param>
/// <param name="Percent">The zoom as shown.</param>
/// <param name="Spans">The text layer's spans.</param>
/// <param name="SpansOnPage">The spans whose middle lies over the drawn page.</param>
/// <param name="Busy">A draw is still running, so the screen may not show the rest yet.</param>
/// <param name="Fit">The fit: <c>width</c>, <c>page</c> or <c>none</c> (a zoom level); <c>null</c> when not reported.</param>
/// <param name="OverflowsWidth">The page is wider than the pane, so it scrolls sideways.</param>
public sealed record ViewerDiagnostics(
  string? LoadId,
  string? Text,
  int Marks,
  bool IsOcr,
  bool Tinted,
  int Rotation,
  int Percent,
  int Spans,
  int SpansOnPage,
  bool Busy,
  string? Fit,
  bool OverflowsWidth)
{
  /// <summary>
  /// Reads what the web view returned. A web view hands a script's string back JSON-encoded, so a JSON string holding the
  /// object is read too.
  /// </summary>
  /// <param name="json">The script's result.</param>
  /// <returns>The diagnostics, or <c>null</c> when <paramref name="json"/> is blank or not an object of the expected shape.</returns>
  public static ViewerDiagnostics? Parse(string? json)
  {
    if (string.IsNullOrWhiteSpace(json))
    {
      return null;
    }

    try
    {
      using (JsonDocument document = JsonDocument.Parse(json))
      {
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.String)
        {
          return Parse(root.GetString());
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
          return null;
        }

        return new ViewerDiagnostics(
          StringOf(root, "loadId"),
          StringOf(root, "text"),
          IntOf(root, "marks"),
          BoolOf(root, "isOcr"),
          BoolOf(root, "tinted"),
          IntOf(root, "rotation"),
          IntOf(root, "percent"),
          IntOf(root, "spans"),
          IntOf(root, "spansOnPage"),
          BoolOf(root, "busy"),
          StringOf(root, "fit"),
          BoolOf(root, "overflowsWidth"));
      }
    }
    catch (JsonException)
    {
      return null;
    }
  }

  private static string? StringOf(JsonElement root, string name) =>
    root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

  private static int IntOf(JsonElement root, string name) =>
    root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : 0;

  private static bool BoolOf(JsonElement root, string name) =>
    root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
}