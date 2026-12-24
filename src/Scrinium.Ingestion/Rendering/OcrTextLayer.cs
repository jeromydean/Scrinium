using System.Globalization;
using System.Reflection;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using Scrinium.Core.Ingestion;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Writes OCR'd words into a one-page PDF as invisible text (render mode 3), so pdf.js can select, copy and find them
/// (VIEW-2, <c>docs/benchmarks/VIEW-2.md</c>). The page's own content and resources are left as they are; one content
/// stream is appended, after the page's content wrapped in <c>q</c>/<c>Q</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Mapping.</b> hOCR pixels are on the page as Tika rendered it: rotated by <c>/Rotate</c> and cropped to the crop
/// box. A pixel maps to the displayed page by the displayed width (points) over the hOCR page width (pixels), then into
/// user space by a rotation of <c>/Rotate</c> degrees counter-clockwise around the crop box corner that is displayed
/// bottom-left. Each word's text matrix turns by <c>/Rotate</c> plus its line's <c>textangle</c>. On a tilted page
/// (<see cref="OcrPage.SkewDegrees"/>, ING-10) the pixel is first turned by the skew around the image's center, and the
/// matrix by the skew too, so the text runs along the tilted words.
/// </para>
/// <para>
/// <b>Font.</b> Tesseract's glyphless font, as Tesseract's own PDF renderer uses it: Type0 with Identity-H, every glyph
/// 500 units wide and empty, an identity <c>ToUnicode</c>, so any UTF-16 text can be written and <c>Tz</c> stretches
/// a word to its box.
/// </para>
/// <para>
/// <b>Words left out.</b> A word with no letter or digit and a confidence under <see cref="MinJunkConfidence"/> (OCR
/// noise from form fields, such as <c>|</c>) is not written; it stays in the page text. A word's trailing space is
/// stretched to the next word only when the gap is at most <see cref="MaxGapLineHeights"/> line heights, so no span
/// reaches across an empty field.
/// </para>
/// </remarks>
public static class OcrTextLayer
{
  /// <summary>Words with no letter or digit are written only from this confidence up.</summary>
  public const int MinJunkConfidence = 50;

  /// <summary>The widest gap, in line heights, that a word's trailing space is stretched across.</summary>
  public const double MaxGapLineHeights = 1.5;

  /// <summary>The font's resource name on the page; its presence marks a page that already has the layer.</summary>
  public const string FontResourceName = "/ScriniumOcr";

  private const string FontName = "/GlyphLessFont";
  private const double GlyphWidth = 0.5;
  private const string FontResource = "Scrinium.Ingestion.Rendering.GlyphLessFont.ttf";

  private static readonly Lazy<byte[]> Font = new(LoadFont);

  private static readonly string ToUnicodeCMap = string.Join(
    '\n',
    "/CIDInit /ProcSet findresource begin",
    "12 dict begin",
    "begincmap",
    "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def",
    "/CMapName /Adobe-Identity-UCS def",
    "/CMapType 2 def",
    "1 begincodespacerange",
    "<0000> <FFFF>",
    "endcodespacerange",
    "1 beginbfrange",
    "<0000> <FFFF> <0000>",
    "endbfrange",
    "endcmap",
    "CMapName currentdict /CMap defineresource pop",
    "end",
    "end");

  /// <summary>
  /// Returns <paramref name="pagePdf"/> with <paramref name="page"/>'s words added as invisible text. A page that
  /// already has the layer (<see cref="HasLayer(byte[])"/>), or an OCR page without words to write, comes back unchanged.
  /// </summary>
  /// <param name="pagePdf">A one-page PDF.</param>
  /// <param name="page">What OCR read on that page.</param>
  /// <returns>The PDF's bytes (the same array when nothing was written).</returns>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="pagePdf"/> can't be read, or has other than one page.</exception>
  public static byte[] Apply(byte[] pagePdf, OcrPage page)
  {
    ArgumentNullException.ThrowIfNull(pagePdf);
    ArgumentNullException.ThrowIfNull(page);

    if (page.Width <= 0 || page.Height <= 0 || !page.Lines.Any(l => l.Words.Any(IsWritten)))
    {
      return pagePdf;
    }

    using (PdfDocument document = Open(pagePdf, PdfDocumentOpenMode.Modify))
    {
      PdfPage pdfPage = document.Pages[0];
      if (HasLayer(pdfPage))
      {
        return pagePdf;
      }

      PageGeometry geometry = PageGeometry.Of(pdfPage, page);
      string content = BuildContent(page, geometry);
      AddFont(document, pdfPage);
      document.Options.CompressContentStreams = true;
      pdfPage.Contents.PrependContent().CreateStream(Encoding.ASCII.GetBytes("q\n"));
      pdfPage.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(content));

      using (MemoryStream output = new())
      {
        document.Save(output);
        return output.ToArray();
      }
    }
  }

  /// <summary>Whether the one-page PDF already has a layer written by <see cref="Apply"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="pagePdf"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="pagePdf"/> can't be read, or has other than one page.</exception>
  public static bool HasLayer(byte[] pagePdf)
  {
    ArgumentNullException.ThrowIfNull(pagePdf);

    using (PdfDocument document = Open(pagePdf, PdfDocumentOpenMode.Import))
    {
      return HasLayer(document.Pages[0]);
    }
  }

  private static PdfDocument Open(byte[] pagePdf, PdfDocumentOpenMode mode)
  {
    PdfDocument document;
    try
    {
      document = PdfReader.Open(new MemoryStream(pagePdf, writable: false), mode);
    }
    catch (Exception ex) when (ex is PdfReaderException or InvalidOperationException or FormatException or IndexOutOfRangeException or NullReferenceException)
    {
      throw new ArgumentException("The page PDF can't be read.", nameof(pagePdf), ex);
    }

    if (document.PageCount != 1)
    {
      int count = document.PageCount;
      document.Dispose();
      throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"A page PDF has one page; this one has {count}."), nameof(pagePdf));
    }

    return document;
  }

  private static bool HasLayer(PdfPage page) =>
    page.Resources.Elements.GetDictionary("/Font")?.Elements.ContainsKey(FontResourceName) == true;

  private static bool IsWritten(OcrWord word) =>
    word.Text.Length > 0 && (word.Confidence >= MinJunkConfidence || word.Text.Any(char.IsLetterOrDigit));

  private static string BuildContent(OcrPage page, PageGeometry geometry)
  {
    StringBuilder content = new();
    content.Append("Q\nq\nBT\n3 Tr\n");
    foreach (OcrLine line in page.Lines)
    {
      List<OcrWord> words = line.Words.Where(IsWritten).ToList();
      for (int i = 0; i < words.Count; i++)
      {
        AppendWord(content, geometry, line, words[i], i + 1 < words.Count ? words[i + 1] : null);
      }
    }

    content.Append("ET\nQ\n");
    return content.ToString();
  }

  // One word: its own text matrix at the start of its baseline, sized to the line, stretched (with its trailing
  // space when the next word is near) to reach the next word or its own end.
  private static void AppendWord(StringBuilder content, PageGeometry geometry, OcrLine line, OcrWord word, OcrWord? next)
  {
    OcrBox box = word.Box;
    double lineThickness = line.TextAngle is 90 or 270 ? line.Box.Width : line.Box.Height;
    double size = line.XSize > 0 ? line.XSize : lineThickness;
    (double gap, double toNext, double own, double startX, double startY) = line.TextAngle switch
    {
      90 => (next is null ? 0 : box.Top - next.Box.Bottom, next is null ? 0 : box.Bottom - next.Box.Bottom, box.Height, box.Right, box.Bottom),
      180 => (next is null ? 0 : box.Left - next.Box.Right, next is null ? 0 : box.Right - next.Box.Right, box.Width, box.Right, box.Top),
      270 => (next is null ? 0 : next.Box.Top - box.Bottom, next is null ? 0 : next.Box.Top - box.Top, box.Height, box.Left, box.Top),
      _ => (
        next is null ? 0 : next.Box.Left - box.Right,
        next is null ? 0 : next.Box.Left - box.Left,
        box.Width,
        box.Left,
        line.Box.Bottom + line.BaselineOffset + (line.BaselineSlope * (box.Left - line.Box.Left))),
    };

    bool withSpace = next is not null && gap >= 0 && gap <= MaxGapLineHeights * lineThickness;
    string text = withSpace ? word.Text + " " : word.Text;
    double lengthPx = withSpace ? toNext : own;

    bool vertical = line.TextAngle is 90 or 270;
    double fontSize = Math.Max(1, size * (vertical ? geometry.ScaleX : geometry.ScaleY));
    double length = Math.Max(0.5, lengthPx * (vertical ? geometry.ScaleY : geometry.ScaleX));
    byte[] codes = Encoding.BigEndianUnicode.GetBytes(text);
    double scaling = 100 * length / (codes.Length / 2 * GlyphWidth * fontSize);

    (double x, double y) = geometry.ToUser(startX, startY);
    double angle = (line.TextAngle + geometry.Rotation + geometry.Skew) * Math.PI / 180;
    double cos = Math.Round(Math.Cos(angle), 6);
    double sin = Math.Round(Math.Sin(angle), 6);
    content
      .Append(Number(cos)).Append(' ').Append(Number(sin)).Append(' ').Append(Number(-sin)).Append(' ').Append(Number(cos)).Append(' ')
      .Append(Number(x)).Append(' ').Append(Number(y)).Append(" Tm ")
      .Append(FontResourceName).Append(' ').Append(Number(fontSize)).Append(" Tf ")
      .Append(Number(scaling)).Append(" Tz <")
      .Append(Convert.ToHexString(codes)).Append("> Tj\n");
  }

  private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

  private static void AddFont(PdfDocument document, PdfPage page)
  {
    byte[] font = Font.Value;
    PdfDictionary fontFile = Stream(document, PdfImagePage.Deflate(font));
    fontFile.Elements["/Length1"] = new PdfInteger(font.Length);

    // Every CID maps to glyph 1, the font's one empty glyph.
    byte[] cidToGid = new byte[65536 * 2];
    for (int i = 1; i < cidToGid.Length; i += 2)
    {
      cidToGid[i] = 1;
    }

    PdfDictionary cidToGidMap = Stream(document, PdfImagePage.Deflate(cidToGid));
    PdfDictionary toUnicode = Stream(document, PdfImagePage.Deflate(Encoding.ASCII.GetBytes(ToUnicodeCMap)));

    PdfDictionary descriptor = new(document);
    descriptor.Elements["/Type"] = new PdfName("/FontDescriptor");
    descriptor.Elements["/FontName"] = new PdfName(FontName);
    descriptor.Elements["/Flags"] = new PdfInteger(5);
    descriptor.Elements["/FontBBox"] = new PdfLiteral("[0 0 500 1000]");
    descriptor.Elements["/ItalicAngle"] = new PdfInteger(0);
    descriptor.Elements["/Ascent"] = new PdfInteger(1000);
    descriptor.Elements["/Descent"] = new PdfInteger(0);
    descriptor.Elements["/CapHeight"] = new PdfInteger(1000);
    descriptor.Elements["/StemV"] = new PdfInteger(80);
    descriptor.Elements["/FontFile2"] = Reference(fontFile);
    document.Internals.AddObject(descriptor);

    PdfDictionary cidFont = new(document);
    cidFont.Elements["/Type"] = new PdfName("/Font");
    cidFont.Elements["/Subtype"] = new PdfName("/CIDFontType2");
    cidFont.Elements["/BaseFont"] = new PdfName(FontName);
    cidFont.Elements["/CIDSystemInfo"] = new PdfLiteral("<< /Registry (Adobe) /Ordering (Identity) /Supplement 0 >>");
    cidFont.Elements["/FontDescriptor"] = Reference(descriptor);
    cidFont.Elements["/DW"] = new PdfInteger(500);
    cidFont.Elements["/CIDToGIDMap"] = Reference(cidToGidMap);
    document.Internals.AddObject(cidFont);

    PdfDictionary type0 = new(document);
    type0.Elements["/Type"] = new PdfName("/Font");
    type0.Elements["/Subtype"] = new PdfName("/Type0");
    type0.Elements["/BaseFont"] = new PdfName(FontName);
    type0.Elements["/Encoding"] = new PdfName("/Identity-H");
    type0.Elements["/DescendantFonts"] = new PdfArray(document, Reference(cidFont));
    type0.Elements["/ToUnicode"] = Reference(toUnicode);
    document.Internals.AddObject(type0);

    PdfDictionary resources = page.Resources;
    PdfDictionary? fonts = resources.Elements.GetDictionary("/Font");
    if (fonts is null)
    {
      fonts = new PdfDictionary(document);
      resources.Elements["/Font"] = fonts;
    }

    fonts.Elements[FontResourceName] = Reference(type0);
  }

  private static PdfDictionary Stream(PdfDocument document, byte[] deflated)
  {
    PdfDictionary stream = new(document);
    stream.CreateStream(deflated);
    stream.Elements["/Filter"] = new PdfName("/FlateDecode");
    document.Internals.AddObject(stream);
    return stream;
  }

  // AddObject has just given the object a reference; PDFsharp types it as nullable.
  private static PdfReference Reference(PdfObject added) =>
    added.Reference ?? throw new InvalidOperationException("The PDF object was not added to the document.");

  private static byte[] LoadFont()
  {
    using (Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(FontResource))
    {
      if (stream is null)
      {
        throw new InvalidOperationException($"The embedded font {FontResource} is missing.");
      }

      using (MemoryStream copy = new())
      {
        stream.CopyTo(copy);
        return copy.ToArray();
      }
    }
  }

  // Where hOCR pixels land in user space: the displayed page, then /Rotate around the displayed bottom-left corner.
  private sealed record PageGeometry(double ScaleX, double ScaleY, double DisplayedHeight, double OriginX, double OriginY, int Rotation, double Skew, double CenterX, double CenterY)
  {
    public static PageGeometry Of(PdfPage page, OcrPage ocr)
    {
      PdfRectangle crop = page.Elements.GetRectangle("/CropBox");
      if (crop.IsZero)
      {
        crop = page.Elements.GetRectangle("/MediaBox");
      }

      int rotation = ((page.Elements.GetInteger("/Rotate") % 360) + 360) % 360;
      rotation = rotation / 90 * 90;
      double width = crop.X2 - crop.X1;
      double height = crop.Y2 - crop.Y1;
      bool turned = rotation is 90 or 270;
      double displayedWidth = turned ? height : width;
      double displayedHeight = turned ? width : height;
      (double originX, double originY) = rotation switch
      {
        90 => (crop.X2, crop.Y1),
        180 => (crop.X2, crop.Y2),
        270 => (crop.X1, crop.Y2),
        _ => (crop.X1, crop.Y1),
      };
      return new PageGeometry(displayedWidth / ocr.Width, displayedHeight / ocr.Height, displayedHeight, originX, originY, rotation, ocr.SkewDegrees, ocr.Width / 2.0, ocr.Height / 2.0);
    }

    public (double X, double Y) ToUser(double pixelX, double pixelY)
    {
      (double skewSin, double skewCos) = Math.SinCos(Skew * Math.PI / 180);
      double fromCenterX = pixelX - CenterX;
      double fromCenterY = pixelY - CenterY;
      double x = (CenterX + (fromCenterX * skewCos) + (fromCenterY * skewSin)) * ScaleX;
      double y = DisplayedHeight - ((CenterY - (fromCenterX * skewSin) + (fromCenterY * skewCos)) * ScaleY);
      double angle = Rotation * Math.PI / 180;
      double cos = Math.Round(Math.Cos(angle));
      double sin = Math.Round(Math.Sin(angle));
      return (OriginX + (cos * x) - (sin * y), OriginY + (sin * x) + (cos * y));
    }
  }
}