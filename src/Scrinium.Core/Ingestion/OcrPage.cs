using System.Text;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// What OCR read on one page (ING-3, VIEW-2): its words with their positions, from Tesseract's hOCR. The page text
/// (<see cref="Text"/>) is built from the words; the positions let the processing worker write an invisible text
/// layer into the page PDF (<c>docs/benchmarks/VIEW-2.md</c>).
/// </summary>
/// <param name="Width">The width of the page image OCR read, in pixels (hOCR <c>ocr_page</c> box); 0 when no page was found.</param>
/// <param name="Height">The height of the page image OCR read, in pixels; 0 when no page was found.</param>
/// <param name="Lines">The lines, in reading order.</param>
/// <param name="SkewDegrees">
/// How far the text is tilted on the page image, counter-clockwise (ING-10); 0 unless the page was read from a
/// straightened copy. The boxes are then those of the upright text: turning them counter-clockwise by this angle around
/// the center of the page image puts them on the page. Boxes near a corner can lie outside the image before that turn.
/// </param>
public sealed record OcrPage(int Width, int Height, IReadOnlyList<OcrLine> Lines, double SkewDegrees = 0)
{
  /// <summary>A page on which OCR found nothing.</summary>
  public static OcrPage Empty { get; } = new(0, 0, []);

  /// <summary>
  /// The page's text: each line's words joined by spaces, the lines by newlines. Runs of white space and control
  /// characters become one space, lines are trimmed and empty lines dropped, as for text-layer page texts.
  /// <c>""</c> when there are no words.
  /// </summary>
  public string Text
  {
    get
    {
      StringBuilder result = new();
      StringBuilder line = new();
      foreach (OcrLine ocrLine in Lines)
      {
        foreach (OcrWord word in ocrLine.Words)
        {
          line.Append(' ');
          foreach (char c in word.Text)
          {
            bool space = char.IsWhiteSpace(c) || char.IsControl(c);
            if (!space)
            {
              line.Append(c);
            }
            else if (line[^1] != ' ')
            {
              // Control characters can't be stored in PostgreSQL text; like white space, they become one space.
              line.Append(' ');
            }
          }
        }

        AppendLine(result, line);
      }

      return result.ToString();
    }
  }

  private static void AppendLine(StringBuilder result, StringBuilder line)
  {
    string text = CollapseSpaces(line.ToString()).Trim();
    line.Clear();
    if (text.Length == 0)
    {
      return;
    }

    if (result.Length > 0)
    {
      result.Append('\n');
    }

    result.Append(text);
  }

  private static string CollapseSpaces(string text)
  {
    StringBuilder collapsed = new(text.Length);
    foreach (char c in text)
    {
      if (c != ' ' || collapsed.Length == 0 || collapsed[^1] != ' ')
      {
        collapsed.Append(c);
      }
    }

    return collapsed.ToString();
  }
}