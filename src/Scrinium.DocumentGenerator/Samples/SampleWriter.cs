using System.Text;
using Scrinium.Ingestion.Conversion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Writes a <see cref="SampleDocument"/> as a file of its format. Table rows (tab-separated) become aligned columns in
/// text formats and cells in spreadsheets; a heading line keeps its marker only in a PDF, where it is drawn bold.
/// </summary>
public static class SampleWriter
{
  private const string ColumnGap = "  ";

  /// <summary>The document's file bytes.</summary>
  public static byte[] Bytes(SampleDocument document)
  {
    ArgumentNullException.ThrowIfNull(document);
    if (document.Scanned)
    {
      return SampleScanner.Scan(SyntheticPdf.CreateTextDocument(TextPages(document, keepHeadings: true), null, Barcodes(document)), document.Format);
    }

    return document.Format switch
    {
      SampleFormat.Pdf => SyntheticPdf.CreateTextDocument(TextPages(document, keepHeadings: true), document.Info, Barcodes(document)),
      SampleFormat.Docx => SyntheticOfficeFiles.Docx(TextPages(document, keepHeadings: false), document.Info),
      SampleFormat.Odt => SyntheticOfficeFiles.Odt(TextPages(document, keepHeadings: false), document.Info),
      SampleFormat.Rtf => SyntheticOfficeFiles.Rtf([.. TextPages(document, keepHeadings: false).SelectMany(page => page)]),
      SampleFormat.Txt => SyntheticOfficeFiles.Txt(PlainText(document), byteOrderMark: true),
      SampleFormat.Xlsx => SyntheticOfficeFiles.Xlsx(Cells(document), document.Info),
      SampleFormat.Ods => SyntheticOfficeFiles.Ods(Cells(document), document.Info),
      SampleFormat.Pptx => SyntheticOfficeFiles.Pptx(TextPages(document, keepHeadings: false), document.Info),
      SampleFormat.Odp => SyntheticOfficeFiles.Odp(TextPages(document, keepHeadings: false), document.Info),
      _ => throw new ArgumentOutOfRangeException(nameof(document), document.Format, "Not a text format."),
    };
  }

  /// <summary>
  /// The pages as text lines: runs of table rows aligned in columns that fit <see cref="SyntheticPdf.TextLineLength"/>
  /// (a too-wide column is cut, ending in <c>..</c>), headings with or without their marker.
  /// </summary>
  public static IReadOnlyList<IReadOnlyList<string>> TextPages(SampleDocument document, bool keepHeadings)
  {
    ArgumentNullException.ThrowIfNull(document);
    List<IReadOnlyList<string>> pages = [];
    foreach (IReadOnlyList<string> page in document.Pages)
    {
      List<string> lines = [];
      List<string[]> table = [];
      foreach (string line in page)
      {
        if (line.Contains('\t', StringComparison.Ordinal))
        {
          table.Add(line.Split('\t'));
          continue;
        }

        lines.AddRange(Align(table));
        table.Clear();
        lines.Add(keepHeadings ? line : StripHeading(line));
      }

      lines.AddRange(Align(table));
      pages.Add(lines);
    }

    return pages;
  }

  private static List<SyntheticPdfBarcode> Barcodes(SampleDocument document) => document.Barcode is { } barcode ? [barcode.Place()] : [];

  private static string PlainText(SampleDocument document)
  {
    StringBuilder text = new();
    foreach (IReadOnlyList<string> page in TextPages(document, keepHeadings: false))
    {
      if (text.Length > 0)
      {
        text.Append('\n');
      }

      foreach (string line in page)
      {
        text.Append(line).Append('\n');
      }
    }

    return text.ToString();
  }

  private static List<IReadOnlyList<IReadOnlyList<string>>> Cells(SampleDocument document) =>
    [.. document.Pages.Select(page => (IReadOnlyList<IReadOnlyList<string>>)[.. page.Select(line => (IReadOnlyList<string>)StripHeading(line).Split('\t'))])];

  private static string StripHeading(string line) =>
    line.StartsWith(SyntheticPdf.HeadingPrefix, StringComparison.Ordinal) ? line[SyntheticPdf.HeadingPrefix.Length..] : line;

  private static List<string> Align(List<string[]> rows)
  {
    if (rows.Count == 0)
    {
      return [];
    }

    int columns = rows.Max(r => r.Length);
    int[] widths = new int[columns];
    foreach (string[] row in rows)
    {
      for (int i = 0; i < row.Length; i++)
      {
        widths[i] = Math.Max(widths[i], row[i].Length);
      }
    }

    // Narrow the widest column until the row fits the page.
    while (widths.Sum() + (ColumnGap.Length * (columns - 1)) > SyntheticPdf.TextLineLength)
    {
      int widest = Array.IndexOf(widths, widths.Max());
      widths[widest]--;
    }

    return [.. rows.Select(row => string.Join(ColumnGap, row.Select((cell, i) => Fit(cell, widths[i], last: i == row.Length - 1))).TrimEnd())];
  }

  private static string Fit(string cell, int width, bool last)
  {
    string text = cell.Length <= width ? cell : cell[..Math.Max(0, width - 2)] + "..";
    return last ? text : text.PadRight(width);
  }
}