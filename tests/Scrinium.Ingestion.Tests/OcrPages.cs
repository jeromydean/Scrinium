using Scrinium.Core.Ingestion;

namespace Scrinium.Ingestion.Tests;

/// <summary>Builds <see cref="OcrPage"/>s for tests: one line per text line, one word per space-separated part.</summary>
public static class OcrPages
{
  /// <summary>A 1000 × 1000 pixel page whose <see cref="OcrPage.Text"/> is <paramref name="text"/>.</summary>
  public static OcrPage Of(string text)
  {
    ArgumentNullException.ThrowIfNull(text);

    List<OcrLine> lines = [];
    string[] textLines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    for (int l = 0; l < textLines.Length; l++)
    {
      int top = 20 + (l * 40);
      List<OcrWord> words = [];
      int left = 20;
      foreach (string word in textLines[l].Split(' ', StringSplitOptions.RemoveEmptyEntries))
      {
        int width = 10 * word.Length;
        words.Add(new OcrWord(word, new OcrBox(left, top, left + width, top + 30), 90));
        left += width + 10;
      }

      lines.Add(new OcrLine(new OcrBox(20, top, left, top + 30), 0, -5, 25, 0, words));
    }

    return new OcrPage(1000, 1000, lines);
  }
}