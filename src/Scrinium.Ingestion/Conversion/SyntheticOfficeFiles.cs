using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Conversion;

/// <summary>
/// Minimal valid Office and text files, written with <see cref="ZipArchive"/> and raw-string XML, for the dev
/// tools (the sample document set, TEST-5) and the conversion tests. Obviously synthetic text only. Every ZIP
/// entry has the same fixed timestamp, so the same input always gives the same bytes.
/// </summary>
public static class SyntheticOfficeFiles
{
  private const string XmlHeader = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
  private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

  // Every ZIP entry gets this time instead of "now", so the bytes don't depend on the clock.
  private static readonly DateTimeOffset EntryTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

  /// <summary>The text of page, sheet or slide <paramref name="number"/> (counted from 1).</summary>
  public static string TextOf(int number) => "Scrinium synthetic page " + number.ToString(CultureInfo.InvariantCulture);

  /// <summary>A DOCX with one paragraph per item, each on its own page.</summary>
  public static byte[] Docx(IReadOnlyList<string> pages)
  {
    ArgumentNullException.ThrowIfNull(pages);
    return Docx(OneLineEach(pages), null);
  }

  /// <summary>
  /// A DOCX like <see cref="Docx(IReadOnlyList{string})"/> that also has core properties (<c>docProps/core.xml</c>):
  /// a title, an author, keywords in one string, and a creation date with a zone (ING-5).
  /// </summary>
  public static byte[] Docx(IReadOnlyList<string> pages, string title, string author, string keywords, DateTimeOffset created)
  {
    ArgumentNullException.ThrowIfNull(pages);
    ArgumentNullException.ThrowIfNull(title);
    ArgumentNullException.ThrowIfNull(author);
    ArgumentNullException.ThrowIfNull(keywords);
    return Docx(OneLineEach(pages), new SyntheticDocumentInfo(Title: title, Author: author, Keywords: keywords, Created: created));
  }

  /// <summary>A DOCX with one paragraph per line; each page's lines start on a new page.</summary>
  /// <param name="pages">The lines of each page.</param>
  /// <param name="info">Core properties (title, author, subject, keywords, created, modified), or <c>null</c> for none.</param>
  /// <exception cref="ArgumentNullException"><paramref name="pages"/> or one of its entries is null.</exception>
  public static byte[] Docx(IReadOnlyList<IReadOnlyList<string>> pages, SyntheticDocumentInfo? info)
  {
    ArgumentNullException.ThrowIfNull(pages);
    StringBuilder body = new();
    for (int i = 0; i < pages.Count; i++)
    {
      if (i > 0)
      {
        body.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");
      }

      foreach (string line in Lines(pages[i], nameof(pages)))
      {
        body.Append("<w:p><w:r><w:t>").Append(SecurityElement.Escape(line)).Append("</w:t></w:r></w:p>");
      }
    }

    List<(string Path, string Content)> entries =
    [
      ("[Content_Types].xml", $"""
        {XmlHeader}
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>{CoreOverride(info)}</Types>
        """),
      ("_rels/.rels", $"""
        {XmlHeader}
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/officeDocument" Target="word/document.xml"/>{CoreRelationship(info)}</Relationships>
        """),
    ];
    AddCoreProperties(entries, info);
    entries.Add(("word/document.xml", $"""
      {XmlHeader}
      <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}<w:sectPr/></w:body></w:document>
      """));
    return Zip([.. entries]);
  }

  /// <summary>An XLSX with one worksheet per item, each holding the item's text in cell A1.</summary>
  public static byte[] Xlsx(IReadOnlyList<string> sheets)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    return Xlsx(sheets.Select(text => (IReadOnlyList<IReadOnlyList<string>>)[[text ?? throw new ArgumentNullException(nameof(sheets))]]).ToList(), null);
  }

  /// <summary>An XLSX with one worksheet per item; each worksheet holds its rows of cells from A1, as text.</summary>
  /// <param name="sheets">Each worksheet's rows, each row's cells.</param>
  /// <param name="info">Core properties, or <c>null</c> for none.</param>
  /// <exception cref="ArgumentNullException"><paramref name="sheets"/> or one of its entries is null.</exception>
  public static byte[] Xlsx(IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> sheets, SyntheticDocumentInfo? info)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    StringBuilder overrides = new();
    StringBuilder workbookSheets = new();
    StringBuilder workbookRels = new();
    List<(string Path, string Content)> sheetEntries = new();
    for (int i = 0; i < sheets.Count; i++)
    {
      int n = i + 1;
      overrides.Append(CultureInfo.InvariantCulture, $"<Override PartName=\"/xl/worksheets/sheet{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
      workbookSheets.Append(CultureInfo.InvariantCulture, $"<sheet name=\"Sheet{n}\" sheetId=\"{n}\" r:id=\"rId{n}\"/>");
      workbookRels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{n}\" Type=\"{RelNs}/worksheet\" Target=\"worksheets/sheet{n}.xml\"/>");
      sheetEntries.Add(($"xl/worksheets/sheet{n}.xml", $"""
        {XmlHeader}
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>{SheetRows(sheets[i] ?? throw new ArgumentNullException(nameof(sheets)))}</sheetData></worksheet>
        """));
    }

    List<(string Path, string Content)> entries =
    [
      .. sheetEntries,
      ("[Content_Types].xml", $"""
        {XmlHeader}
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>{overrides}{CoreOverride(info)}</Types>
        """),
      ("_rels/.rels", $"""
        {XmlHeader}
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/officeDocument" Target="xl/workbook.xml"/>{CoreRelationship(info)}</Relationships>
        """),
      ("xl/workbook.xml", $"""
        {XmlHeader}
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="{RelNs}"><sheets>{workbookSheets}</sheets></workbook>
        """),
      ("xl/_rels/workbook.xml.rels", $"""
        {XmlHeader}
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{workbookRels}</Relationships>
        """),
    ];
    AddCoreProperties(entries, info);
    return Zip([.. entries]);
  }

  /// <summary>A PPTX with one slide per item.</summary>
  public static byte[] Pptx(IReadOnlyList<string> slides)
  {
    ArgumentNullException.ThrowIfNull(slides);
    return Pptx(OneLineEach(slides), null);
  }

  /// <summary>A PPTX with one slide per item; each slide shows its lines in one text box (a single line large, several smaller).</summary>
  /// <param name="slides">The lines of each slide.</param>
  /// <param name="info">Core properties, or <c>null</c> for none.</param>
  /// <exception cref="ArgumentNullException"><paramref name="slides"/> or one of its entries is null.</exception>
  public static byte[] Pptx(IReadOnlyList<IReadOnlyList<string>> slides, SyntheticDocumentInfo? info)
  {
    ArgumentNullException.ThrowIfNull(slides);
    const string Ns = "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"";
    const string EmptyTree = "<p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/></p:spTree></p:cSld>";

    StringBuilder overrides = new();
    StringBuilder slideIds = new();
    StringBuilder presentationRels = new();
    List<(string Path, string Content)> entries = new();
    for (int i = 0; i < slides.Count; i++)
    {
      int n = i + 1;
      IReadOnlyList<string> lines = Lines(slides[i], nameof(slides));
      // One line keeps the original large single-line box; several lines get a taller box and smaller text.
      int size = lines.Count <= 1 ? 3200 : 1800;
      int height = lines.Count <= 1 ? 1371600 : 5029200;
      StringBuilder paragraphs = new();
      foreach (string line in lines)
      {
        paragraphs.Append(CultureInfo.InvariantCulture, $"<a:p><a:r><a:rPr lang=\"en-US\" sz=\"{size}\"/><a:t>{SecurityElement.Escape(line)}</a:t></a:r></a:p>");
      }

      overrides.Append(CultureInfo.InvariantCulture, $"<Override PartName=\"/ppt/slides/slide{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>");
      slideIds.Append(CultureInfo.InvariantCulture, $"<p:sldId id=\"{255 + n}\" r:id=\"rId{n + 1}\"/>");
      presentationRels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{n + 1}\" Type=\"{RelNs}/slide\" Target=\"slides/slide{n}.xml\"/>");
      entries.Add(($"ppt/slides/slide{n}.xml", $"""
        {XmlHeader}
        <p:sld {Ns}><p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/><p:sp><p:nvSpPr><p:cNvPr id="2" name="Text"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x="914400" y="914400"/><a:ext cx="7315200" cy="{height}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr><p:txBody><a:bodyPr/>{paragraphs}</p:txBody></p:sp></p:spTree></p:cSld></p:sld>
        """));
      entries.Add(($"ppt/slides/_rels/slide{n}.xml.rels", $"""
        {XmlHeader}
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/slideLayout" Target="../slideLayouts/slideLayout1.xml"/></Relationships>
        """));
    }

    entries.Add(("[Content_Types].xml", $"""
      {XmlHeader}
      <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/><Override PartName="/ppt/slideMasters/slideMaster1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml"/><Override PartName="/ppt/slideLayouts/slideLayout1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml"/><Override PartName="/ppt/theme/theme1.xml" ContentType="application/vnd.openxmlformats-officedocument.theme+xml"/>{overrides}{CoreOverride(info)}</Types>
      """));
    entries.Add(("_rels/.rels", $"""
      {XmlHeader}
      <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/officeDocument" Target="ppt/presentation.xml"/>{CoreRelationship(info)}</Relationships>
      """));
    AddCoreProperties(entries, info);
    entries.Add(("ppt/presentation.xml", $"""
      {XmlHeader}
      <p:presentation {Ns}><p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst><p:sldIdLst>{slideIds}</p:sldIdLst><p:sldSz cx="9144000" cy="6858000"/><p:notesSz cx="6858000" cy="9144000"/></p:presentation>
      """));
    entries.Add(("ppt/_rels/presentation.xml.rels", $"""
      {XmlHeader}
      <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/slideMaster" Target="slideMasters/slideMaster1.xml"/>{presentationRels}</Relationships>
      """));
    entries.Add(("ppt/slideMasters/slideMaster1.xml", $"""
      {XmlHeader}
      <p:sldMaster {Ns}>{EmptyTree}<p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/><p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst></p:sldMaster>
      """));
    entries.Add(("ppt/slideMasters/_rels/slideMaster1.xml.rels", $"""
      {XmlHeader}
      <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/slideLayout" Target="../slideLayouts/slideLayout1.xml"/><Relationship Id="rId2" Type="{RelNs}/theme" Target="../theme/theme1.xml"/></Relationships>
      """));
    entries.Add(("ppt/slideLayouts/slideLayout1.xml", $"""
      {XmlHeader}
      <p:sldLayout {Ns} type="blank">{EmptyTree}</p:sldLayout>
      """));
    entries.Add(("ppt/slideLayouts/_rels/slideLayout1.xml.rels", $"""
      {XmlHeader}
      <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/slideMaster" Target="../slideMasters/slideMaster1.xml"/></Relationships>
      """));
    entries.Add(("ppt/theme/theme1.xml", $"""
      {XmlHeader}
      <a:theme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" name="Scrinium"><a:themeElements><a:clrScheme name="Scrinium"><a:dk1><a:srgbClr val="000000"/></a:dk1><a:lt1><a:srgbClr val="FFFFFF"/></a:lt1><a:dk2><a:srgbClr val="1F1F1F"/></a:dk2><a:lt2><a:srgbClr val="EEEEEE"/></a:lt2><a:accent1><a:srgbClr val="4472C4"/></a:accent1><a:accent2><a:srgbClr val="ED7D31"/></a:accent2><a:accent3><a:srgbClr val="A5A5A5"/></a:accent3><a:accent4><a:srgbClr val="FFC000"/></a:accent4><a:accent5><a:srgbClr val="5B9BD5"/></a:accent5><a:accent6><a:srgbClr val="70AD47"/></a:accent6><a:hlink><a:srgbClr val="0563C1"/></a:hlink><a:folHlink><a:srgbClr val="954F72"/></a:folHlink></a:clrScheme><a:fontScheme name="Scrinium"><a:majorFont><a:latin typeface="Arial"/><a:ea typeface=""/><a:cs typeface=""/></a:majorFont><a:minorFont><a:latin typeface="Arial"/><a:ea typeface=""/><a:cs typeface=""/></a:minorFont></a:fontScheme><a:fmtScheme name="Scrinium"><a:fillStyleLst><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:fillStyleLst><a:lnStyleLst><a:ln w="9525"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln><a:ln w="9525"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln><a:ln w="9525"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln></a:lnStyleLst><a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst><a:bgFillStyleLst><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>
      """));
    return Zip([.. entries]);
  }

  /// <summary>An ODT with one paragraph per item, each on its own page.</summary>
  public static byte[] Odt(IReadOnlyList<string> pages)
  {
    ArgumentNullException.ThrowIfNull(pages);
    return Odt(OneLineEach(pages), null);
  }

  /// <summary>An ODT with one paragraph per line; each page's lines start on a new page.</summary>
  /// <param name="pages">The lines of each page.</param>
  /// <param name="info">Document properties (<c>meta.xml</c>), or <c>null</c> for none.</param>
  /// <exception cref="ArgumentNullException"><paramref name="pages"/> or one of its entries is null.</exception>
  public static byte[] Odt(IReadOnlyList<IReadOnlyList<string>> pages, SyntheticDocumentInfo? info)
  {
    ArgumentNullException.ThrowIfNull(pages);
    StringBuilder body = new();
    for (int i = 0; i < pages.Count; i++)
    {
      IReadOnlyList<string> lines = Lines(pages[i], nameof(pages));
      for (int j = 0; j < lines.Count; j++)
      {
        body.Append(i > 0 && j == 0 ? "<text:p text:style-name=\"Break\">" : "<text:p>").Append(SecurityElement.Escape(lines[j])).Append("</text:p>");
      }
    }

    return Odf(
      "application/vnd.oasis.opendocument.text",
      $"""
        {XmlHeader}
        <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0" xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0" office:version="1.3"><office:automatic-styles><style:style style:name="Break" style:family="paragraph"><style:paragraph-properties fo:break-before="page"/></style:style></office:automatic-styles><office:body><office:text>{body}</office:text></office:body></office:document-content>
        """,
      info);
  }

  /// <summary>An ODS with one table per item, each holding the item's text in cell A1.</summary>
  public static byte[] Ods(IReadOnlyList<string> sheets)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    return Ods(sheets.Select(text => (IReadOnlyList<IReadOnlyList<string>>)[[text ?? throw new ArgumentNullException(nameof(sheets))]]).ToList(), null);
  }

  /// <summary>An ODS with one table per item; each table holds its rows of text cells.</summary>
  /// <param name="sheets">Each table's rows, each row's cells.</param>
  /// <param name="info">Document properties, or <c>null</c> for none.</param>
  /// <exception cref="ArgumentNullException"><paramref name="sheets"/> or one of its entries is null.</exception>
  public static byte[] Ods(IReadOnlyList<IReadOnlyList<IReadOnlyList<string>>> sheets, SyntheticDocumentInfo? info)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    StringBuilder body = new();
    for (int i = 0; i < sheets.Count; i++)
    {
      body.Append(CultureInfo.InvariantCulture, $"<table:table table:name=\"Sheet{i + 1}\">");
      foreach (IReadOnlyList<string> row in sheets[i] ?? throw new ArgumentNullException(nameof(sheets)))
      {
        body.Append("<table:table-row>");
        foreach (string cell in Lines(row, nameof(sheets)))
        {
          body.Append("<table:table-cell office:value-type=\"string\"><text:p>").Append(SecurityElement.Escape(cell)).Append("</text:p></table:table-cell>");
        }

        body.Append("</table:table-row>");
      }

      body.Append("</table:table>");
    }

    return Odf(
      "application/vnd.oasis.opendocument.spreadsheet",
      $"""
        {XmlHeader}
        <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0" office:version="1.3"><office:body><office:spreadsheet>{body}</office:spreadsheet></office:body></office:document-content>
        """,
      info);
  }

  /// <summary>An ODP with one slide per item.</summary>
  public static byte[] Odp(IReadOnlyList<string> slides)
  {
    ArgumentNullException.ThrowIfNull(slides);
    return Odp(OneLineEach(slides), null);
  }

  /// <summary>An ODP with one slide per item; each slide shows its lines in one text frame.</summary>
  /// <param name="slides">The lines of each slide.</param>
  /// <param name="info">Document properties, or <c>null</c> for none.</param>
  /// <exception cref="ArgumentNullException"><paramref name="slides"/> or one of its entries is null.</exception>
  public static byte[] Odp(IReadOnlyList<IReadOnlyList<string>> slides, SyntheticDocumentInfo? info)
  {
    ArgumentNullException.ThrowIfNull(slides);
    StringBuilder body = new();
    for (int i = 0; i < slides.Count; i++)
    {
      IReadOnlyList<string> lines = Lines(slides[i], nameof(slides));
      string height = lines.Count <= 1 ? "4cm" : "14cm";
      body.Append(CultureInfo.InvariantCulture, $"<draw:page draw:name=\"Slide{i + 1}\"><draw:frame svg:width=\"20cm\" svg:height=\"{height}\" svg:x=\"2cm\" svg:y=\"2cm\"><draw:text-box>");
      foreach (string line in lines)
      {
        body.Append("<text:p>").Append(SecurityElement.Escape(line)).Append("</text:p>");
      }

      body.Append("</draw:text-box></draw:frame></draw:page>");
    }

    return Odf(
      "application/vnd.oasis.opendocument.presentation",
      $"""
        {XmlHeader}
        <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0" office:version="1.3"><office:body><office:presentation>{body}</office:presentation></office:body></office:document-content>
        """,
      info);
  }

  /// <summary>A one-line RTF file. The text is written as it is (no escaping), so it can hold RTF control words.</summary>
  public static byte[] Rtf(string text)
  {
    ArgumentNullException.ThrowIfNull(text);
    return Encoding.ASCII.GetBytes("{\\rtf1\\ansi\\deff0 {\\fonttbl{\\f0 Arial;}}\\f0\\fs24 " + text + "\\par}");
  }

  /// <summary>
  /// An RTF file with one paragraph per line. <c>\</c>, <c>{</c> and <c>}</c> are escaped and every character outside
  /// ASCII is written as a <c>\uN?</c> Unicode escape, so any text survives.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="lines"/> or one of its entries is null.</exception>
  public static byte[] Rtf(IReadOnlyList<string> lines)
  {
    StringBuilder body = new();
    foreach (string line in Lines(lines, nameof(lines)))
    {
      foreach (char c in line)
      {
        if (c is '\\' or '{' or '}')
        {
          body.Append('\\').Append(c);
        }
        else if (c is >= ' ' and <= '~')
        {
          body.Append(c);
        }
        else
        {
          // RTF's \u takes a signed 16-bit number; the ? is the fallback for readers without Unicode.
          body.Append("\\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
        }
      }

      body.Append("\\par\n");
    }

    return Encoding.ASCII.GetBytes("{\\rtf1\\ansi\\deff0 {\\fonttbl{\\f0 Arial;}}\\f0\\fs22\n" + body + "}");
  }

  /// <summary>A text file in UTF-8, with or without a byte order mark.</summary>
  public static byte[] Txt(string text, bool byteOrderMark)
  {
    ArgumentNullException.ThrowIfNull(text);
    byte[] body = Encoding.UTF8.GetBytes(text);
    return byteOrderMark ? [.. Encoding.UTF8.GetPreamble(), .. body] : body;
  }

  private static List<IReadOnlyList<string>> OneLineEach(IReadOnlyList<string> items) =>
    items.Select(item => (IReadOnlyList<string>)[item ?? throw new ArgumentNullException(nameof(items))]).ToList();

  private static IReadOnlyList<string> Lines(IReadOnlyList<string>? lines, string parameterName)
  {
    if (lines is null || lines.Any(line => line is null))
    {
      throw new ArgumentNullException(parameterName);
    }

    return lines;
  }

  private static string SheetRows(IReadOnlyList<IReadOnlyList<string>> rows)
  {
    StringBuilder xml = new();
    for (int r = 0; r < rows.Count; r++)
    {
      int rowNumber = r + 1;
      xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{rowNumber}\">");
      IReadOnlyList<string> cells = Lines(rows[r], "sheets");
      for (int c = 0; c < cells.Count; c++)
      {
        xml.Append(CultureInfo.InvariantCulture, $"<c r=\"{ColumnName(c)}{rowNumber}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(cells[c])}</t></is></c>");
      }

      xml.Append("</row>");
    }

    return xml.ToString();
  }

  // 0 -> A, 25 -> Z, 26 -> AA.
  private static string ColumnName(int index)
  {
    string name = string.Empty;
    for (int n = index + 1; n > 0; n = (n - 1) / 26)
    {
      name = (char)('A' + ((n - 1) % 26)) + name;
    }

    return name;
  }

  private static bool HasCoreProperties(SyntheticDocumentInfo? info) =>
    info is not null
    && (info.Title is not null || info.Author is not null || info.Subject is not null || info.Keywords is not null
      || info.Created is not null || info.Modified is not null);

  private static string CoreOverride(SyntheticDocumentInfo? info) =>
    HasCoreProperties(info) ? "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" : string.Empty;

  private static string CoreRelationship(SyntheticDocumentInfo? info) =>
    HasCoreProperties(info) ? "<Relationship Id=\"rIdCore\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" : string.Empty;

  private static void AddCoreProperties(List<(string Path, string Content)> entries, SyntheticDocumentInfo? info)
  {
    if (info is null || !HasCoreProperties(info))
    {
      return;
    }

    StringBuilder properties = new();
    AppendElement(properties, "dc:title", info.Title);
    AppendElement(properties, "dc:creator", info.Author);
    AppendElement(properties, "dc:subject", info.Subject);
    AppendElement(properties, "cp:keywords", info.Keywords);
    if (info.Created is { } created)
    {
      properties.Append("<dcterms:created xsi:type=\"dcterms:W3CDTF\">").Append(W3cDate(created)).Append("</dcterms:created>");
    }

    if (info.Modified is { } modified)
    {
      properties.Append("<dcterms:modified xsi:type=\"dcterms:W3CDTF\">").Append(W3cDate(modified)).Append("</dcterms:modified>");
    }

    entries.Add(("docProps/core.xml", $"""
      {XmlHeader}
      <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">{properties}</cp:coreProperties>
      """));
  }

  private static string OdfMeta(SyntheticDocumentInfo info)
  {
    StringBuilder meta = new();
    AppendElement(meta, "dc:title", info.Title);
    AppendElement(meta, "meta:initial-creator", info.Author);
    AppendElement(meta, "dc:creator", info.Author);
    AppendElement(meta, "dc:subject", info.Subject);
    AppendElement(meta, "meta:keyword", info.Keywords);
    AppendElement(meta, "meta:creation-date", info.Created is { } created ? W3cDate(created) : null);
    AppendElement(meta, "dc:date", info.Modified is { } modified ? W3cDate(modified) : null);
    return $"""
      {XmlHeader}
      <office:document-meta xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:meta="urn:oasis:names:tc:opendocument:xmlns:meta:1.0" office:version="1.3"><office:meta>{meta}</office:meta></office:document-meta>
      """;
  }

  private static void AppendElement(StringBuilder xml, string name, string? value)
  {
    if (value is not null)
    {
      xml.Append('<').Append(name).Append('>').Append(SecurityElement.Escape(value)).Append("</").Append(name).Append('>');
    }
  }

  private static string W3cDate(DateTimeOffset time) => time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);

  private static byte[] Odf(string mimeType, string content, SyntheticDocumentInfo? info)
  {
    bool hasMeta = HasCoreProperties(info);
    string metaEntry = hasMeta ? "<manifest:file-entry manifest:full-path=\"meta.xml\" manifest:media-type=\"text/xml\"/>" : string.Empty;
    List<(string Path, string Content)> entries =
    [
      ("mimetype", mimeType),
      ("META-INF/manifest.xml", $"""
        {XmlHeader}
        <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.3"><manifest:file-entry manifest:full-path="/" manifest:media-type="{mimeType}"/><manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/>{metaEntry}</manifest:manifest>
        """),
      ("content.xml", content),
    ];
    if (hasMeta && info is not null)
    {
      entries.Add(("meta.xml", OdfMeta(info)));
    }

    return Zip([.. entries]);
  }

  // The first entry is "mimetype" for ODF; the order is kept as given.
  private static byte[] Zip(params (string Path, string Content)[] entries)
  {
    using (MemoryStream output = new())
    {
      using (ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true))
      {
        foreach ((string path, string content) in entries)
        {
          ZipArchiveEntry entry = archive.CreateEntry(path, path == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
          entry.LastWriteTime = EntryTime;
          using (Stream stream = entry.Open())
          {
            stream.Write(new UTF8Encoding(false).GetBytes(content));
          }
        }
      }

      return output.ToArray();
    }
  }
}