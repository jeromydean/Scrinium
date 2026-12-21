using System.Globalization;
using System.Text;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Writes minimal valid PDFs (A4, standard Helvetica, lines of text) without a PDF library: a single
/// page (<see cref="CreatePage"/>) or an obviously synthetic multi-page document whose pages look
/// different (<see cref="CreateDocument"/>), for the dev tools and tests.
/// </summary>
public static class SyntheticPdf
{
  /// <summary>The page width in points (A4).</summary>
  public const int PageWidth = 595;

  /// <summary>The page height in points (A4).</summary>
  public const int PageHeight = 842;

  /// <summary>The note on every page of <see cref="CreateDocument"/>.</summary>
  public const string SyntheticNote = "Synthetic test document made by Scrinium; no real data.";

  private const int FontSize = 14;
  private const int Leading = 20;
  private const int Margin = 72;
  private const int PageNumberSize = 160;
  private const int PageNumberBaseline = 560;

  /// <summary>
  /// The background colors of <see cref="CreateDocument"/>'s pages, in order, repeating: peach,
  /// lavender, pale yellow, pale teal. None is the light blue or light green of the old mock splitter.
  /// </summary>
  public static IReadOnlyList<(byte Red, byte Green, byte Blue)> PageColors { get; } =
  [
    (255, 204, 153),
    (204, 187, 255),
    (255, 240, 150),
    (150, 220, 210),
  ];

  /// <summary>Creates a PDF with one page showing <paramref name="lines"/> from the top left.</summary>
  /// <param name="lines">
  /// The lines of text. <c>\</c>, <c>(</c> and <c>)</c> are escaped; characters outside printable
  /// ASCII become <c>?</c>.
  /// </param>
  /// <returns>The PDF file's bytes.</returns>
  public static byte[] CreatePage(IReadOnlyList<string> lines)
  {
    ArgumentNullException.ThrowIfNull(lines);

    return Write(
    [
      "<< /Type /Catalog /Pages 2 0 R >>",
      "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
      Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>"),
      "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
      Stream(TextBlock(lines)),
    ]);
  }

  /// <summary>
  /// Creates a multi-page PDF. Page <c>n</c> is filled with <see cref="PageColors"/>[(n - 1) mod 4],
  /// shows <c>n</c> large in its upper half (the middle of the page stays the background color) and its
  /// lines of text at the top, followed by "Page n of N" and <see cref="SyntheticNote"/>.
  /// </summary>
  /// <param name="pages">The lines of each page; one entry per page.</param>
  /// <returns>The PDF file's bytes.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="pages"/> or one of its entries is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="pages"/> is empty.</exception>
  public static byte[] CreateDocument(IReadOnlyList<IReadOnlyList<string>> pages)
  {
    ArgumentNullException.ThrowIfNull(pages);
    if (pages.Count == 0)
    {
      throw new ArgumentException("A document needs at least one page.", nameof(pages));
    }

    // 1 catalog, 2 page tree, 3 and 4 fonts, then a page and its content stream per page.
    string kids = string.Join(' ', Enumerable.Range(0, pages.Count).Select(i => Invariant($"{5 + (2 * i)} 0 R")));
    List<string> objects =
    [
      "<< /Type /Catalog /Pages 2 0 R >>",
      Invariant($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>"),
      "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
      "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
    ];

    for (int i = 0; i < pages.Count; i++)
    {
      IReadOnlyList<string> lines = pages[i] ?? throw new ArgumentNullException(nameof(pages), "A page's lines can't be null.");
      objects.Add(Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {6 + (2 * i)} 0 R >>"));
      objects.Add(Stream(DocumentPage(i, pages.Count, lines)));
    }

    return Write(objects);
  }

  /// <summary>
  /// Returns <paramref name="text"/> as the inside of a PDF string literal: <c>\</c>, <c>(</c> and
  /// <c>)</c> escaped, and every character outside printable ASCII (0x20 to 0x7E) replaced by <c>?</c>.
  /// </summary>
  public static string EscapeText(string text)
  {
    ArgumentNullException.ThrowIfNull(text);

    StringBuilder escaped = new(text.Length);
    foreach (char c in text)
    {
      if (c is '\\' or '(' or ')')
      {
        escaped.Append('\\').Append(c);
      }
      else if (c is >= ' ' and <= '~')
      {
        escaped.Append(c);
      }
      else
      {
        escaped.Append('?');
      }
    }

    return escaped.ToString();
  }

  private static string DocumentPage(int index, int count, IReadOnlyList<string> lines)
  {
    (byte red, byte green, byte blue) = PageColors[index % PageColors.Count];
    string number = (index + 1).ToString(CultureInfo.InvariantCulture);
    StringBuilder content = new();
    content.Append(Invariant($"{Component(red)} {Component(green)} {Component(blue)} rg\n0 0 {PageWidth} {PageHeight} re f\n0 0 0 rg\n"));
    content.Append(Invariant($"BT\n/F2 {PageNumberSize} Tf\n{Margin} {PageNumberBaseline} Td\n({number}) Tj\nET\n"));
    List<string> all = [.. lines, Invariant($"Page {index + 1} of {count}"), SyntheticNote];
    content.Append(TextBlock(all));
    return content.ToString();
  }

  private static string TextBlock(IReadOnlyList<string> lines)
  {
    StringBuilder content = new();
    content.Append("BT\n");
    content.Append(Invariant($"/F1 {FontSize} Tf\n{Leading} TL\n{Margin} {PageHeight - Margin} Td\n"));
    for (int i = 0; i < lines.Count; i++)
    {
      if (i > 0)
      {
        content.Append("T*\n");
      }

      content.Append('(').Append(EscapeText(lines[i] ?? string.Empty)).Append(") Tj\n");
    }

    content.Append("ET");
    return content.ToString();
  }

  private static string Stream(string content) =>
    Invariant($"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}\nendstream");

  // Writes the objects as 1 0 obj, 2 0 obj, ..., then a cross-reference table with each one's true offset.
  private static byte[] Write(List<string> objects)
  {
    using (MemoryStream pdf = new())
    {
      // The second line's bytes above 127 mark the file as binary for transfer tools.
      WriteAscii(pdf, "%PDF-1.4\n");
      pdf.Write([0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]);

      List<long> offsets = [];
      for (int i = 0; i < objects.Count; i++)
      {
        offsets.Add(pdf.Position);
        WriteAscii(pdf, Invariant($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"));
      }

      long xref = pdf.Position;
      int size = offsets.Count + 1;
      StringBuilder table = new();
      table.Append(Invariant($"xref\n0 {size}\n"));
      table.Append("0000000000 65535 f \n");
      foreach (long offset in offsets)
      {
        // Every entry is exactly 20 bytes.
        table.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
      }

      table.Append(Invariant($"trailer\n<< /Size {size} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
      WriteAscii(pdf, table.ToString());
      return pdf.ToArray();
    }
  }

  private static string Component(byte value) => (value / 255.0).ToString("0.###", CultureInfo.InvariantCulture);

  private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

  private static void WriteAscii(Stream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text));
}