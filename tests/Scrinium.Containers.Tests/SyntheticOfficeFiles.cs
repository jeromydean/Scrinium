using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Scrinium.Containers.Tests;

/// <summary>
/// Minimal valid Office and text files, written with <see cref="ZipArchive"/> and raw-string XML, for tests
/// of the conversion. Obviously synthetic text only. One page, sheet or slide per item of the list.
/// </summary>
public static class SyntheticOfficeFiles
{
  private const string XmlHeader = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";

  /// <summary>The text of page, sheet or slide <paramref name="number"/> (counted from 1).</summary>
  public static string TextOf(int number) => "Scrinium synthetic page " + number.ToString(CultureInfo.InvariantCulture);

  /// <summary>A DOCX with one paragraph per item, each on its own page.</summary>
  public static byte[] Docx(IReadOnlyList<string> pages)
  {
    ArgumentNullException.ThrowIfNull(pages);
    StringBuilder body = new();
    for (int i = 0; i < pages.Count; i++)
    {
      if (i > 0)
      {
        body.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");
      }

      body.Append("<w:p><w:r><w:t>").Append(SecurityElement.Escape(pages[i])).Append("</w:t></w:r></w:p>");
    }

    return Zip(
      ("[Content_Types].xml", $"""
        {XmlHeader}
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>
        """),
      ("_rels/.rels", $"""
        {XmlHeader}
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
        """),
      ("word/document.xml", $"""
        {XmlHeader}
        <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}<w:sectPr/></w:body></w:document>
        """));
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
    StringBuilder body = new();
    for (int i = 0; i < pages.Count; i++)
    {
      if (i > 0)
      {
        body.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");
      }

      body.Append("<w:p><w:r><w:t>").Append(SecurityElement.Escape(pages[i])).Append("</w:t></w:r></w:p>");
    }

    string createdText = created.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
    return Zip(
      ("[Content_Types].xml", $"""
        {XmlHeader}
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/></Types>
        """),
      ("_rels/.rels", $"""
        {XmlHeader}
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/></Relationships>
        """),
      ("docProps/core.xml", $"""
        {XmlHeader}
        <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"><dc:title>{SecurityElement.Escape(title)}</dc:title><dc:creator>{SecurityElement.Escape(author)}</dc:creator><cp:keywords>{SecurityElement.Escape(keywords)}</cp:keywords><dcterms:created xsi:type="dcterms:W3CDTF">{createdText}</dcterms:created></cp:coreProperties>
        """),
      ("word/document.xml", $"""
        {XmlHeader}
        <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}<w:sectPr/></w:body></w:document>
        """));
  }

  /// <summary>An XLSX with one worksheet per item, each holding the item's text in cell A1.</summary>
  public static byte[] Xlsx(IReadOnlyList<string> sheets)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    StringBuilder overrides = new();
    StringBuilder workbookSheets = new();
    StringBuilder workbookRels = new();
    List<(string Path, string Content)> entries = new();
    for (int i = 0; i < sheets.Count; i++)
    {
      int n = i + 1;
      overrides.Append(CultureInfo.InvariantCulture, $"<Override PartName=\"/xl/worksheets/sheet{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
      workbookSheets.Append(CultureInfo.InvariantCulture, $"<sheet name=\"Sheet{n}\" sheetId=\"{n}\" r:id=\"rId{n}\"/>");
      workbookRels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{n}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{n}.xml\"/>");
      entries.Add(($"xl/worksheets/sheet{n}.xml", $"""
        {XmlHeader}
        <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>{SecurityElement.Escape(sheets[i])}</t></is></c></row></sheetData></worksheet>
        """));
    }

    entries.Add(("[Content_Types].xml", $"""
      {XmlHeader}
      <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>{overrides}</Types>
      """));
    entries.Add(("_rels/.rels", $"""
      {XmlHeader}
      <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
      """));
    entries.Add(("xl/workbook.xml", $"""
      {XmlHeader}
      <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>{workbookSheets}</sheets></workbook>
      """));
    entries.Add(("xl/_rels/workbook.xml.rels", $"""
      {XmlHeader}
      <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{workbookRels}</Relationships>
      """));
    return Zip([.. entries]);
  }

  /// <summary>A PPTX with one slide per item.</summary>
  public static byte[] Pptx(IReadOnlyList<string> slides)
  {
    ArgumentNullException.ThrowIfNull(slides);
    const string Ns = "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"";
    const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string EmptyTree = "<p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/></p:spTree></p:cSld>";

    StringBuilder overrides = new();
    StringBuilder slideIds = new();
    StringBuilder presentationRels = new();
    List<(string Path, string Content)> entries = new();
    for (int i = 0; i < slides.Count; i++)
    {
      int n = i + 1;
      overrides.Append(CultureInfo.InvariantCulture, $"<Override PartName=\"/ppt/slides/slide{n}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>");
      slideIds.Append(CultureInfo.InvariantCulture, $"<p:sldId id=\"{255 + n}\" r:id=\"rId{n + 1}\"/>");
      presentationRels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rId{n + 1}\" Type=\"{RelNs}/slide\" Target=\"slides/slide{n}.xml\"/>");
      entries.Add(($"ppt/slides/slide{n}.xml", $"""
        {XmlHeader}
        <p:sld {Ns}><p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/><p:sp><p:nvSpPr><p:cNvPr id="2" name="Text"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr><p:spPr><a:xfrm><a:off x="914400" y="914400"/><a:ext cx="7315200" cy="1371600"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr><p:txBody><a:bodyPr/><a:p><a:r><a:rPr lang="en-US" sz="3200"/><a:t>{SecurityElement.Escape(slides[i])}</a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld></p:sld>
        """));
      entries.Add(($"ppt/slides/_rels/slide{n}.xml.rels", $"""
        {XmlHeader}
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/slideLayout" Target="../slideLayouts/slideLayout1.xml"/></Relationships>
        """));
    }

    entries.Add(("[Content_Types].xml", $"""
      {XmlHeader}
      <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/><Override PartName="/ppt/slideMasters/slideMaster1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml"/><Override PartName="/ppt/slideLayouts/slideLayout1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml"/><Override PartName="/ppt/theme/theme1.xml" ContentType="application/vnd.openxmlformats-officedocument.theme+xml"/>{overrides}</Types>
      """));
    entries.Add(("_rels/.rels", $"""
      {XmlHeader}
      <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{RelNs}/officeDocument" Target="ppt/presentation.xml"/></Relationships>
      """));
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
    StringBuilder body = new();
    for (int i = 0; i < pages.Count; i++)
    {
      body.Append(i == 0 ? "<text:p>" : "<text:p text:style-name=\"Break\">").Append(SecurityElement.Escape(pages[i])).Append("</text:p>");
    }

    return Odf(
      "application/vnd.oasis.opendocument.text",
      $"""
        {XmlHeader}
        <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0" xmlns:fo="urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0" office:version="1.3"><office:automatic-styles><style:style style:name="Break" style:family="paragraph"><style:paragraph-properties fo:break-before="page"/></style:style></office:automatic-styles><office:body><office:text>{body}</office:text></office:body></office:document-content>
        """);
  }

  /// <summary>An ODS with one table per item, each holding the item's text in cell A1.</summary>
  public static byte[] Ods(IReadOnlyList<string> sheets)
  {
    ArgumentNullException.ThrowIfNull(sheets);
    StringBuilder body = new();
    for (int i = 0; i < sheets.Count; i++)
    {
      body.Append(CultureInfo.InvariantCulture, $"<table:table table:name=\"Sheet{i + 1}\"><table:table-row><table:table-cell office:value-type=\"string\"><text:p>{SecurityElement.Escape(sheets[i])}</text:p></table:table-cell></table:table-row></table:table>");
    }

    return Odf(
      "application/vnd.oasis.opendocument.spreadsheet",
      $"""
        {XmlHeader}
        <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0" office:version="1.3"><office:body><office:spreadsheet>{body}</office:spreadsheet></office:body></office:document-content>
        """);
  }

  /// <summary>An ODP with one slide per item.</summary>
  public static byte[] Odp(IReadOnlyList<string> slides)
  {
    ArgumentNullException.ThrowIfNull(slides);
    StringBuilder body = new();
    for (int i = 0; i < slides.Count; i++)
    {
      body.Append(CultureInfo.InvariantCulture, $"<draw:page draw:name=\"Slide{i + 1}\"><draw:frame svg:width=\"20cm\" svg:height=\"4cm\" svg:x=\"2cm\" svg:y=\"2cm\"><draw:text-box><text:p>{SecurityElement.Escape(slides[i])}</text:p></draw:text-box></draw:frame></draw:page>");
    }

    return Odf(
      "application/vnd.oasis.opendocument.presentation",
      $"""
        {XmlHeader}
        <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" xmlns:draw="urn:oasis:names:tc:opendocument:xmlns:drawing:1.0" xmlns:svg="urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0" office:version="1.3"><office:body><office:presentation>{body}</office:presentation></office:body></office:document-content>
        """);
  }

  /// <summary>A one-line RTF file.</summary>
  public static byte[] Rtf(string text)
  {
    ArgumentNullException.ThrowIfNull(text);
    return Encoding.ASCII.GetBytes("{\\rtf1\\ansi\\deff0 {\\fonttbl{\\f0 Arial;}}\\f0\\fs24 " + text + "\\par}");
  }

  /// <summary>A text file in UTF-8, with or without a byte order mark.</summary>
  public static byte[] Txt(string text, bool byteOrderMark)
  {
    ArgumentNullException.ThrowIfNull(text);
    byte[] body = Encoding.UTF8.GetBytes(text);
    return byteOrderMark ? [.. Encoding.UTF8.GetPreamble(), .. body] : body;
  }

  private static byte[] Odf(string mimeType, string content) => Zip(
    ("mimetype", mimeType),
    ("META-INF/manifest.xml", $"""
      {XmlHeader}
      <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.3"><manifest:file-entry manifest:full-path="/" manifest:media-type="{mimeType}"/><manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/></manifest:manifest>
      """),
    ("content.xml", content));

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