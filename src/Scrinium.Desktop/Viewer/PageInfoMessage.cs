using System.Text.Json;
using Scrinium.Client.Viewing;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// Reads the <c>info:</c> message <c>viewer.js</c> sends after drawing a page (UI-18, VIEW-2):
/// <c>info:{"seq":3,"percent":87,"hasText":true,"isOcr":false,"marks":2}</c>. The page is untrusted,
/// so anything else is refused rather than guessed at.
/// </summary>
public static class PageInfoMessage
{
  /// <summary>The message's prefix.</summary>
  public const string Prefix = "info:";

  /// <summary>Reads a message; <c>false</c> when it isn't a well-formed <c>info:</c> message.</summary>
  /// <param name="body">The web message.</param>
  /// <param name="sequence">The page load it answers (see <see cref="PdfPageScript.ShowPage(byte[], PageViewState, int)"/>).</param>
  /// <param name="info">What the page reported.</param>
  public static bool TryParse(string? body, out int sequence, out PageInfo info)
  {
    sequence = 0;
    info = new PageInfo(100, false, false, 0);
    if (body is null || !body.StartsWith(Prefix, StringComparison.Ordinal))
    {
      return false;
    }

    try
    {
      using (JsonDocument document = JsonDocument.Parse(body.AsMemory(Prefix.Length)))
      {
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
          || !root.TryGetProperty("seq", out JsonElement seq) || !TryGetInt(seq, out sequence)
          || !root.TryGetProperty("percent", out JsonElement percent) || !TryGetInt(percent, out int percentValue)
          || !root.TryGetProperty("hasText", out JsonElement hasText) || !IsBoolean(hasText)
          || !root.TryGetProperty("isOcr", out JsonElement isOcr) || !IsBoolean(isOcr)
          || !root.TryGetProperty("marks", out JsonElement marks) || !TryGetInt(marks, out int marksValue)
          || percentValue <= 0
          || marksValue < 0)
        {
          sequence = 0;
          return false;
        }

        info = new PageInfo(percentValue, hasText.GetBoolean(), isOcr.GetBoolean(), marksValue);
        return true;
      }
    }
    catch (JsonException)
    {
      sequence = 0;
      return false;
    }
  }

  private static bool TryGetInt(JsonElement element, out int value)
  {
    value = 0;
    return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
  }

  private static bool IsBoolean(JsonElement element) =>
    element.ValueKind is JsonValueKind.True or JsonValueKind.False;
}