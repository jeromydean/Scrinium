using System.IO.Compression;
using System.Security;
using System.Text;

namespace Scrinium.Ingestion.Conversion;

/// <summary>
/// Writes a minimal valid DOCX without a package, for the dev tools and tests, as
/// <see cref="Rendering.SyntheticPdf"/> does for PDF. Obviously synthetic text only.
/// </summary>
public static class SyntheticDocx
{
  private const string XmlHeader = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""";

  /// <summary>Creates a DOCX with one paragraph per item of <paramref name="pages"/>, each on its own page.</summary>
  /// <param name="pages">The text of each page, one paragraph per page, separated by a page break.</param>
  /// <returns>The DOCX file's bytes.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="pages"/> is null.</exception>
  public static byte[] CreateDocument(IReadOnlyList<string> pages)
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

    using (MemoryStream output = new())
    {
      using (ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true))
      {
        WriteEntry(archive, "[Content_Types].xml", $"""
          {XmlHeader}
          <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>
          """);
        WriteEntry(archive, "_rels/.rels", $"""
          {XmlHeader}
          <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
          """);
        WriteEntry(archive, "word/document.xml", $"""
          {XmlHeader}
          <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}<w:sectPr/></w:body></w:document>
          """);
      }

      return output.ToArray();
    }
  }

  private static void WriteEntry(ZipArchive archive, string path, string content)
  {
    ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Optimal);
    using (Stream stream = entry.Open())
    {
      stream.Write(new UTF8Encoding(false).GetBytes(content));
    }
  }
}