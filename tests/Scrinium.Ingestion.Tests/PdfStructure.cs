using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Scrinium.Ingestion.Tests;

/// <summary>
/// Checks the structure of a PDF without a PDF library: header, end marker, <c>startxref</c>, every
/// cross-reference offset, the trailer's <c>/Size</c>, and every stream's <c>/Length</c>.
/// </summary>
public static partial class PdfStructure
{
  /// <summary>Asserts that <paramref name="pdf"/> is structurally valid.</summary>
  /// <returns>The file as text, one char per byte (Latin-1), for further checks.</returns>
  public static string AssertValid(byte[] pdf)
  {
    ArgumentNullException.ThrowIfNull(pdf);
    string text = Encoding.Latin1.GetString(pdf);

    Assert.StartsWith("%PDF-1.4\n", text, StringComparison.Ordinal);
    Assert.EndsWith("%%EOF", text.TrimEnd('\r', '\n'), StringComparison.Ordinal);

    int startxref = text.LastIndexOf("startxref\n", StringComparison.Ordinal);
    Assert.True(startxref >= 0, "No startxref.");
    int xref = int.Parse(text[(startxref + "startxref\n".Length)..].Split('\n')[0], CultureInfo.InvariantCulture);
    Assert.Equal("xref\n", text.Substring(xref, 5));

    string[] rows = text[xref..].Split('\n');
    string[] subsection = rows[1].Split(' ');
    Assert.Equal("0", subsection[0]);
    int count = int.Parse(subsection[1], CultureInfo.InvariantCulture);
    for (int i = 0; i < count; i++)
    {
      string entry = rows[2 + i];
      Assert.Equal(19, entry.Length); // 20 bytes with the line feed.
      if (i == 0)
      {
        Assert.Equal("0000000000 65535 f ", entry);
        continue;
      }

      Assert.EndsWith(" 00000 n ", entry, StringComparison.Ordinal);
      int offset = int.Parse(entry[..10], CultureInfo.InvariantCulture);
      Assert.StartsWith($"{i} 0 obj\n", text[offset..], StringComparison.Ordinal);
    }

    Match size = SizePattern().Match(text, xref);
    Assert.True(size.Success, "No /Size in the trailer.");
    Assert.Equal(count, int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture));
    Assert.Contains("/Root 1 0 R", text[xref..], StringComparison.Ordinal);

    MatchCollection streams = StreamPattern().Matches(text);
    Assert.NotEmpty(streams);
    foreach (Match stream in streams)
    {
      int length = int.Parse(stream.Groups[1].Value, CultureInfo.InvariantCulture);
      Assert.StartsWith("\nendstream", text[(stream.Index + stream.Length + length)..], StringComparison.Ordinal);
    }

    return text;
  }

  /// <summary>Returns the string literals drawn with <c>Tj</c>, as written (still escaped).</summary>
  public static IReadOnlyList<string> ShownStrings(string pdfText) =>
    ShownStringPattern().Matches(pdfText).Select(m => m.Groups[1].Value).ToList();

  [GeneratedRegex(@"/Size (\d+)")]
  private static partial Regex SizePattern();

  [GeneratedRegex(@"/Length (\d+) >>\nstream\n")]
  private static partial Regex StreamPattern();

  [GeneratedRegex(@"\(((?:\\.|[^\\)])*)\) Tj")]
  private static partial Regex ShownStringPattern();
}