using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Scrinium.Core.Ingestion;

namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>
/// Reads Tika's answer from the OCR preset with Tesseract's hOCR output (VIEW-2, <c>docs/benchmarks/VIEW-2.md</c>):
/// <c>&lt;div class="page"&gt;</c> directly inside <c>&lt;body&gt;</c>, holding a <c>div class="ocr_page"</c>
/// (<c>bbox 0 0 w h</c>), its lines (<c>ocr_line</c> and the other line classes, with <c>bbox</c>, <c>baseline</c>,
/// <c>x_size</c> and <c>textangle</c>) and their words (<c>span class="ocrx_word"</c>, with <c>bbox</c> and
/// <c>x_wconf</c>).
/// </summary>
public static class HocrReader
{
  private static readonly XmlReaderSettings Settings = new()
  {
    DtdProcessing = DtdProcessing.Prohibit,
    XmlResolver = null,
    CheckCharacters = false,
    IgnoreComments = true,
    IgnoreProcessingInstructions = true,
  };

  // Tesseract writes lines as ocr_line, and headings, captions and floating text as these.
  private static readonly HashSet<string> LineClasses = new(StringComparer.Ordinal) { "ocr_line", "ocr_header", "ocr_caption", "ocr_textfloat" };

  /// <summary>
  /// Reads the pages of a PDF answer, or returns <c>null</c> when Tika parsed the file as another type (its
  /// <c>&lt;meta name="Content-Type"&gt;</c> names a type other than <c>application/pdf</c>; an answer without that
  /// meta is read).
  /// </summary>
  /// <param name="xhtml">Tika's answer.</param>
  /// <returns>One page per page div, in order. A page div without an <c>ocr_page</c> is <see cref="OcrPage.Empty"/>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="xhtml"/> is null.</exception>
  /// <exception cref="XmlException">The answer isn't well-formed XML.</exception>
  /// <exception cref="FormatException">An hOCR element lacks its box or has numbers that can't be read.</exception>
  public static IReadOnlyList<OcrPage>? ReadPdf(string xhtml)
  {
    ArgumentNullException.ThrowIfNull(xhtml);

    XDocument document;
    using (StringReader text = new(WithoutDeclaration(xhtml)))
    using (XmlReader reader = XmlReader.Create(text, Settings))
    {
      document = XDocument.Load(reader);
    }

    XElement? root = document.Root;
    XElement? head = root?.Elements().FirstOrDefault(e => e.Name.LocalName == "head");
    string? contentType = head?.Elements()
      .FirstOrDefault(e => e.Name.LocalName == "meta" && (string?)e.Attribute("name") == "Content-Type")
      ?.Attribute("content")?.Value;
    if (contentType is not null && !contentType.Split(';')[0].Trim().Equals("application/pdf", StringComparison.OrdinalIgnoreCase))
    {
      return null;
    }

    XElement? body = root?.Elements().FirstOrDefault(e => e.Name.LocalName == "body");
    if (body is null)
    {
      return [];
    }

    List<OcrPage> pages = [];
    foreach (XElement pageDiv in body.Elements().Where(e => e.Name.LocalName == "div" && ClassOf(e) == "page"))
    {
      pages.Add(ReadPage(pageDiv));
    }

    return pages;
  }

  private static OcrPage ReadPage(XElement pageDiv)
  {
    XElement? ocrPage = pageDiv.Descendants().FirstOrDefault(e => ClassOf(e) == "ocr_page");
    if (ocrPage is null)
    {
      return OcrPage.Empty;
    }

    OcrBox pageBox = Box(TitleOf(ocrPage));
    List<OcrLine> lines = [];
    foreach (XElement line in ocrPage.Descendants().Where(e => LineClasses.Contains(ClassOf(e) ?? string.Empty)))
    {
      string title = TitleOf(line);
      List<OcrWord> words = [];
      foreach (XElement word in line.Descendants().Where(e => ClassOf(e) == "ocrx_word"))
      {
        string text = word.Value.Trim();
        if (text.Length == 0)
        {
          continue;
        }

        string wordTitle = TitleOf(word);
        double[]? confidence = Property(wordTitle, "x_wconf");
        words.Add(new OcrWord(text, Box(wordTitle), confidence is { Length: > 0 } ? (int)Math.Round(confidence[0]) : 0));
      }

      if (words.Count == 0)
      {
        continue;
      }

      double[] baseline = Property(title, "baseline") ?? [0, 0];
      double[]? xSize = Property(title, "x_size");
      double[]? angle = Property(title, "textangle");
      lines.Add(new OcrLine(
        Box(title),
        baseline.Length > 0 ? baseline[0] : 0,
        baseline.Length > 1 ? baseline[1] : 0,
        xSize is { Length: > 0 } ? xSize[0] : 0,
        NormalizeAngle(angle is { Length: > 0 } ? angle[0] : 0),
        words));
    }

    return new OcrPage(pageBox.Width, pageBox.Height, lines);
  }

  // As TikaPageTextReader: a BOM, leading white space or the declaration would make the reader fail.
  private static string WithoutDeclaration(string xhtml)
  {
    string trimmed = xhtml.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
    if (!trimmed.StartsWith("<?xml", StringComparison.Ordinal))
    {
      return trimmed;
    }

    int end = trimmed.IndexOf("?>", StringComparison.Ordinal);
    return end < 0 ? trimmed : trimmed[(end + 2)..];
  }

  // hOCR's textangle is in degrees counter-clockwise; Tesseract only writes quarter turns.
  private static int NormalizeAngle(double degrees)
  {
    int quarter = (int)Math.Round(degrees / 90.0);
    return ((quarter % 4) + 4) % 4 * 90;
  }

  private static string? ClassOf(XElement element) => (string?)element.Attribute("class");

  private static string TitleOf(XElement element) =>
    (string?)element.Attribute("title") ?? throw new FormatException($"The hOCR element {ClassOf(element)} has no title.");

  private static OcrBox Box(string title)
  {
    double[] box = Property(title, "bbox") ?? throw new FormatException($"The hOCR title \"{title}\" has no bbox.");
    if (box.Length != 4)
    {
      throw new FormatException($"The hOCR bbox in \"{title}\" does not have four numbers.");
    }

    return new OcrBox((int)box[0], (int)box[1], (int)box[2], (int)box[3]);
  }

  // A title is "key v1 v2 ...; key v1 ..."; string values (e.g. image "input") are skipped by the callers' keys.
  private static double[]? Property(string title, string key)
  {
    foreach (string part in title.Split(';'))
    {
      string[] fields = part.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
      if (fields.Length > 1 && fields[0] == key)
      {
        double[] values = new double[fields.Length - 1];
        for (int i = 1; i < fields.Length; i++)
        {
          if (!double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i - 1]))
          {
            throw new FormatException($"The hOCR {key} in \"{title}\" is not a list of numbers.");
          }
        }

        return values;
      }
    }

    return null;
  }
}