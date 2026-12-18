using System.Globalization;
using System.Text;

namespace Scrinium.Ingestion.Rendering;

/// <summary>
/// Writes a minimal valid single-page PDF (A4, standard Helvetica, lines of text) without a PDF
/// library. Used by the mock splitter until real rendering exists (ING-1).
/// </summary>
public static class SyntheticPdf
{
  /// <summary>The page width in points (A4).</summary>
  public const int PageWidth = 595;

  /// <summary>The page height in points (A4).</summary>
  public const int PageHeight = 842;

  private const int FontSize = 14;
  private const int Leading = 20;
  private const int Margin = 72;

  /// <summary>Creates a PDF with one page showing <paramref name="lines"/> from the top left.</summary>
  /// <param name="lines">
  /// The lines of text. <c>\</c>, <c>(</c> and <c>)</c> are escaped; characters outside printable
  /// ASCII become <c>?</c>.
  /// </param>
  /// <returns>The PDF file's bytes.</returns>
  public static byte[] CreatePage(IReadOnlyList<string> lines)
  {
    ArgumentNullException.ThrowIfNull(lines);

    byte[] content = Encoding.ASCII.GetBytes(ContentStream(lines));
    string[] objects =
    [
      "<< /Type /Catalog /Pages 2 0 R >>",
      "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
      Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>"),
      "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
    ];

    using (MemoryStream pdf = new())
    {
      // The second line's bytes above 127 mark the file as binary for transfer tools.
      WriteAscii(pdf, "%PDF-1.4\n");
      pdf.Write([0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]);

      List<long> offsets = [];
      for (int i = 0; i < objects.Length; i++)
      {
        offsets.Add(pdf.Position);
        WriteAscii(pdf, Invariant($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"));
      }

      offsets.Add(pdf.Position);
      WriteAscii(pdf, Invariant($"{objects.Length + 1} 0 obj\n<< /Length {content.Length} >>\nstream\n"));
      pdf.Write(content);
      WriteAscii(pdf, "\nendstream\nendobj\n");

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

  private static string ContentStream(IReadOnlyList<string> lines)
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

  private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

  private static void WriteAscii(Stream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text));
}