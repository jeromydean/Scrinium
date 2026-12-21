using System.Text;
using System.Xml;

namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>
/// Reads the page texts out of Tika's XHTML for a PDF (<c>PUT /tika/xml</c>): one text per
/// <c>&lt;div class="page"&gt;</c> directly inside <c>&lt;body&gt;</c>, in order (ING-5, <c>docs/benchmarks/ING-5.md</c>).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Link annotations (<c>div class="annotation"</c>) and anything inside a nested <c>div class="embedded"</c> are left out.</item>
/// <item>
/// Reading stops at the first <c>div class="embedded"</c> directly inside <c>&lt;body&gt;</c>: after it come the
/// attachments, and an attached PDF brings its own page divs. Form-field values (<c>div class="acroform"</c>) and the
/// outline come after the last page and belong to no page, so they are left out too.
/// </item>
/// <item>
/// Tika 3.x wrote XML 1.1, which <see cref="XmlReader"/> doesn't read, and character references that XML 1.0 forbids
/// (<c>&amp;#0;</c>); Tika 4.x writes neither, but a page's text may still hold control characters. A declaration is
/// skipped, characters aren't checked, and control characters are removed from the text. DTDs are refused and
/// nothing is resolved.
/// </item>
/// <item>Whitespace is tidied: each line's runs of spaces become one space, empty lines go, and the text is trimmed.</item>
/// </list>
/// </remarks>
public static class TikaPageTextReader
{
  private static readonly XmlReaderSettings Settings = new()
  {
    DtdProcessing = DtdProcessing.Prohibit,
    XmlResolver = null,
    CheckCharacters = false,
    IgnoreComments = true,
    IgnoreProcessingInstructions = true,
  };

  // The end of one of these ends a line; inline elements (a, b, i, span, …) don't.
  private static readonly HashSet<string> BlockElements = new(StringComparer.Ordinal)
  {
    "p", "div", "li", "ul", "ol", "table", "tr", "td", "th", "blockquote", "pre", "dd", "dt",
    "h1", "h2", "h3", "h4", "h5", "h6",
  };

  /// <summary>Reads the page texts.</summary>
  /// <param name="xhtml">Tika's answer.</param>
  /// <returns>One text per page, in order; <c>""</c> for a page without text. Empty when there are no page divs.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="xhtml"/> is null.</exception>
  /// <exception cref="XmlException">The answer isn't well-formed XML.</exception>
  public static IReadOnlyList<string> Read(string xhtml) => Read(xhtml, out _);

  /// <summary>
  /// Reads the page texts of a PDF, or returns <c>null</c> when Tika parsed the file as another type: Tika 4.x picks
  /// the parser from the bytes, so bytes that aren't a PDF come back as a 200 that names their real type in
  /// <c>&lt;meta name="Content-Type"&gt;</c> (OPS-6). An answer without that meta is read.
  /// </summary>
  /// <param name="xhtml">Tika's answer.</param>
  /// <returns>As <see cref="Read(string)"/>, or <c>null</c> when the answer names a type other than <c>application/pdf</c>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="xhtml"/> is null.</exception>
  /// <exception cref="XmlException">The answer isn't well-formed XML.</exception>
  public static IReadOnlyList<string>? ReadPdf(string xhtml)
  {
    List<string> pages = Read(xhtml, out string? contentType);
    return contentType is null || IsPdf(contentType) ? pages : null;
  }

  private static List<string> Read(string xhtml, out string? contentType)
  {
    ArgumentNullException.ThrowIfNull(xhtml);

    List<string> pages = [];
    contentType = null;
    using (StringReader text = new(WithoutDeclaration(xhtml)))
    using (XmlReader reader = XmlReader.Create(text, Settings))
    {
      if (!MoveToBody(reader, out contentType))
      {
        return pages;
      }

      int bodyDepth = reader.Depth;
      if (reader.IsEmptyElement)
      {
        return pages;
      }

      reader.Read();
      while (!reader.EOF && reader.Depth > bodyDepth)
      {
        if (reader.NodeType != XmlNodeType.Element)
        {
          reader.Read();
          continue;
        }

        string? divClass = DivClass(reader);
        if (divClass == "embedded")
        {
          break;
        }

        if (divClass == "page")
        {
          pages.Add(Tidy(ReadPage(reader)));
          continue;
        }

        reader.Skip();
      }
    }

    return pages;
  }

  // Leaves the reader on the node after the page's end tag.
  private static string ReadPage(XmlReader reader)
  {
    StringBuilder text = new();
    if (reader.IsEmptyElement)
    {
      reader.Read();
      return string.Empty;
    }

    int pageDepth = reader.Depth;
    reader.Read();
    while (!reader.EOF && reader.Depth > pageDepth)
    {
      switch (reader.NodeType)
      {
        case XmlNodeType.Element when DivClass(reader) is "annotation" or "embedded":
          reader.Skip();
          continue;
        case XmlNodeType.Element when reader.LocalName == "br":
          text.Append('\n');
          break;
        case XmlNodeType.Text:
        case XmlNodeType.CDATA:
          text.Append(reader.Value);
          break;
        case XmlNodeType.Whitespace:
        case XmlNodeType.SignificantWhitespace:
          text.Append(' ');
          break;
        case XmlNodeType.EndElement when BlockElements.Contains(reader.LocalName):
          // Each block (a paragraph, a list item) ends a line.
          text.Append('\n');
          break;
        default:
          break;
      }

      reader.Read();
    }

    reader.Read(); // the page's end tag
    return text.ToString();
  }

  // Also returns the first <meta name="Content-Type"> before the body.
  private static bool MoveToBody(XmlReader reader, out string? contentType)
  {
    contentType = null;
    while (reader.Read())
    {
      if (reader.NodeType != XmlNodeType.Element)
      {
        continue;
      }

      if (reader.LocalName == "body")
      {
        return true;
      }

      if (contentType is null && reader.LocalName == "meta" && reader.GetAttribute("name") == "Content-Type")
      {
        contentType = reader.GetAttribute("content");
      }
    }

    return false;
  }

  private static bool IsPdf(string contentType)
  {
    int parameters = contentType.IndexOf(';', StringComparison.Ordinal);
    string essence = (parameters < 0 ? contentType : contentType[..parameters]).Trim();
    return string.Equals(essence, "application/pdf", StringComparison.OrdinalIgnoreCase);
  }

  private static string? DivClass(XmlReader reader) =>
    reader.NodeType == XmlNodeType.Element && reader.LocalName == "div" ? reader.GetAttribute("class") : null;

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

  private static string Tidy(string raw)
  {
    StringBuilder result = new(raw.Length);
    StringBuilder line = new();
    foreach (char c in raw)
    {
      if (c is '\n' or '\r')
      {
        AppendLine(result, line);
        continue;
      }

      bool space = char.IsWhiteSpace(c) || char.IsControl(c);
      if (space)
      {
        // Control characters (\0 and the like) can't be stored in PostgreSQL text; treat them as spaces.
        if (line.Length > 0 && line[^1] != ' ')
        {
          line.Append(' ');
        }

        continue;
      }

      line.Append(c);
    }

    AppendLine(result, line);
    return result.ToString();
  }

  private static void AppendLine(StringBuilder result, StringBuilder line)
  {
    string text = line.ToString().Trim();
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
}