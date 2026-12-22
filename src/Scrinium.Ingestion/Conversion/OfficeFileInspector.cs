using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;

namespace Scrinium.Ingestion.Conversion;

/// <summary>
/// Checks an Office or text original before it is sent to the converter (CONV-1c): finds password
/// protection, macro-enabled files, damaged or mislabelled archives, and zip bombs, with no package
/// beyond <see cref="System.IO.Compression"/>. A TXT file is re-encoded as UTF-8 with a byte order mark so
/// LibreOffice doesn't have to guess the encoding; every other type is passed through unchanged. The API
/// does not open the archive (<c>UploadValidator</c>), so a mislabelled or encrypted file reaches here.
/// </summary>
public sealed class OfficeFileInspector : IConversionInputPreparer
{
  // The OOXML part that names the package's real family, and the namespace fragment its content type
  // must hold (SyntheticOfficeFiles, used by the tests and the sample data, builds exactly these paths).
  private static readonly (string Path, string FamilyToken)[] OoxmlMainParts =
  [
    ("/word/document.xml", "wordprocessingml"),
    ("/xl/workbook.xml", "spreadsheetml"),
    ("/ppt/presentation.xml", "presentationml"),
  ];

  private static readonly byte[] Utf16LittleEndianBom = [0xFF, 0xFE];
  private static readonly byte[] Utf16BigEndianBom = [0xFE, 0xFF];
  private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

  /// <inheritdoc />
  public ReadOnlyMemory<byte> Prepare(ReadOnlyMemory<byte> original, string contentType)
  {
    ArgumentNullException.ThrowIfNull(contentType);

    if (string.Equals(contentType, ContentTypes.PlainText, StringComparison.OrdinalIgnoreCase))
    {
      return PrepareText(original);
    }

    if (IsOoxml(contentType))
    {
      InspectOoxml(original, contentType);
    }
    else if (IsOdf(contentType))
    {
      InspectOdf(original, contentType);
    }

    // Legacy OLE2 (DOC, XLS, PPT) and RTF: signature-only, nothing more is checked here (CONV-1 review
    // question 3). A password-protected legacy file or a renamed .msg fails in the converter (CONV-3).
    return original;
  }

  private static bool IsOoxml(string contentType) =>
    contentType is ContentTypes.Docx or ContentTypes.Xlsx or ContentTypes.Pptx;

  private static bool IsOdf(string contentType) =>
    contentType is ContentTypes.Odt or ContentTypes.Ods or ContentTypes.Odp;

  private static void InspectOoxml(ReadOnlyMemory<byte> original, string contentType)
  {
    if (FileSignature.IsOle2(original.Span))
    {
      // Office stores a password-protected OOXML package as an OLE2 file holding an EncryptedPackage.
      throw new IngestionRejectedException(ConversionLimits.PasswordProtectedMessage);
    }

    string displayName = ContentTypes.DisplayName(contentType);
    using (MemoryStream stream = AsStream(original))
    using (ZipArchive archive = OpenZip(stream, displayName))
    {
      CheckZipBombGuards(archive);
      RejectVbaProject(archive);

      Dictionary<string, string> overrides = ReadContentTypeOverrides(archive, displayName);
      (string expectedPath, string familyToken) = OoxmlMainPart(contentType);
      if (overrides.TryGetValue(expectedPath, out string? mainContentType))
      {
        if (mainContentType.Contains("macroenabled", StringComparison.OrdinalIgnoreCase))
        {
          throw new IngestionRejectedException(UploadValidator.MacroEnabledMessage);
        }

        if (!mainContentType.Contains(familyToken, StringComparison.OrdinalIgnoreCase))
        {
          throw new IngestionRejectedException(ConversionLimits.DamagedOrNotAMessage(displayName));
        }

        return;
      }

      bool anotherFamilyPresent = OoxmlMainParts.Any(part => part.Path != expectedPath && overrides.ContainsKey(part.Path));
      throw new IngestionRejectedException(anotherFamilyPresent
        ? ConversionLimits.WrongFamilyMessage(displayName)
        : ConversionLimits.DamagedOrNotAMessage(displayName));
    }
  }

  private static void InspectOdf(ReadOnlyMemory<byte> original, string contentType)
  {
    string displayName = ContentTypes.DisplayName(contentType);
    using (MemoryStream stream = AsStream(original))
    using (ZipArchive archive = OpenZip(stream, displayName))
    {
      CheckZipBombGuards(archive);

      ZipArchiveEntry mimetypeEntry = archive.GetEntry("mimetype")
        ?? throw new IngestionRejectedException(ConversionLimits.DamagedOrNotAMessage(displayName));
      if (mimetypeEntry.Length > ConversionLimits.MaxZipPartBytes)
      {
        throw new IngestionRejectedException(ConversionLimits.DamagedOrTooLargeMessage);
      }

      if (!string.Equals(ReadEntryText(mimetypeEntry).Trim(), contentType, StringComparison.Ordinal))
      {
        throw new IngestionRejectedException(ConversionLimits.WrongFamilyMessage(displayName));
      }

      ZipArchiveEntry? manifestEntry = archive.GetEntry("META-INF/manifest.xml");
      if (manifestEntry is not null)
      {
        if (manifestEntry.Length > ConversionLimits.MaxZipPartBytes)
        {
          throw new IngestionRejectedException(ConversionLimits.DamagedOrTooLargeMessage);
        }

        XmlDocument manifest = ParseXml(manifestEntry, displayName);
        XmlNamespaceManager namespaces = new(manifest.NameTable);
        namespaces.AddNamespace("manifest", "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0");
        if (manifest.SelectNodes("//manifest:encryption-data", namespaces) is { Count: > 0 })
        {
          throw new IngestionRejectedException(ConversionLimits.PasswordProtectedMessage);
        }
      }

      if (archive.Entries.Any(IsOdfScriptModule))
      {
        throw new IngestionRejectedException(UploadValidator.MacroEnabledMessage);
      }
    }
  }

  // A plain document's "Basic/" folder holds only the empty library container descriptors LibreOffice
  // writes into many documents; an actual macro adds a differently named module file beside them.
  private static bool IsOdfScriptModule(ZipArchiveEntry entry)
  {
    if (!entry.FullName.StartsWith("Basic/", StringComparison.OrdinalIgnoreCase))
    {
      return false;
    }

    string name = Path.GetFileName(entry.FullName);
    return !string.IsNullOrEmpty(name)
      && !string.Equals(name, "script-lb.xml", StringComparison.OrdinalIgnoreCase)
      && !string.Equals(name, "script-lc.xml", StringComparison.OrdinalIgnoreCase);
  }

  private static void RejectVbaProject(ZipArchive archive)
  {
    if (archive.Entries.Any(entry => string.Equals(Path.GetFileName(entry.FullName), "vbaProject.bin", StringComparison.OrdinalIgnoreCase)))
    {
      throw new IngestionRejectedException(UploadValidator.MacroEnabledMessage);
    }
  }

  private static void CheckZipBombGuards(ZipArchive archive)
  {
    if (archive.Entries.Count > ConversionLimits.MaxZipEntries)
    {
      throw new IngestionRejectedException(ConversionLimits.DamagedOrTooLargeMessage);
    }

    long total = 0;
    foreach (ZipArchiveEntry entry in archive.Entries)
    {
      total += entry.Length;
      if (total > ConversionLimits.MaxZipTotalUncompressedBytes)
      {
        throw new IngestionRejectedException(ConversionLimits.DamagedOrTooLargeMessage);
      }
    }
  }

  private static Dictionary<string, string> ReadContentTypeOverrides(ZipArchive archive, string displayName)
  {
    ZipArchiveEntry entry = archive.GetEntry("[Content_Types].xml")
      ?? throw new IngestionRejectedException(ConversionLimits.DamagedOrNotAMessage(displayName));
    if (entry.Length > ConversionLimits.MaxZipPartBytes)
    {
      throw new IngestionRejectedException(ConversionLimits.DamagedOrTooLargeMessage);
    }

    XmlDocument document = ParseXml(entry, displayName);
    XmlNamespaceManager namespaces = new(document.NameTable);
    namespaces.AddNamespace("ct", "http://schemas.openxmlformats.org/package/2006/content-types");
    Dictionary<string, string> overrides = new(StringComparer.Ordinal);
    foreach (XmlNode node in document.SelectNodes("//ct:Override", namespaces) ?? throw new IngestionRejectedException(ConversionLimits.DamagedOrNotAMessage(displayName)))
    {
      string? partName = node.Attributes?["PartName"]?.Value;
      string? type = node.Attributes?["ContentType"]?.Value;
      if (partName is not null && type is not null)
      {
        overrides[partName] = type;
      }
    }

    return overrides;
  }

  private static (string Path, string FamilyToken) OoxmlMainPart(string contentType) =>
    contentType switch
    {
      ContentTypes.Docx => OoxmlMainParts[0],
      ContentTypes.Xlsx => OoxmlMainParts[1],
      ContentTypes.Pptx => OoxmlMainParts[2],
      _ => throw new ArgumentException($"{contentType} is not an OOXML type.", nameof(contentType)),
    };

  private static ZipArchive OpenZip(Stream stream, string displayName)
  {
    try
    {
      return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
    }
    catch (InvalidDataException ex)
    {
      throw new IngestionRejectedException(ConversionLimits.DamagedOrNotAMessage(displayName), ex);
    }
  }

  private static XmlDocument ParseXml(ZipArchiveEntry entry, string displayName)
  {
    try
    {
      using (Stream entryStream = entry.Open())
      {
        XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using (XmlReader reader = XmlReader.Create(entryStream, settings))
        {
          XmlDocument document = new();
          document.Load(reader);
          return document;
        }
      }
    }
    catch (XmlException ex)
    {
      throw new IngestionRejectedException(ConversionLimits.DamagedOrNotAMessage(displayName), ex);
    }
  }

  private static string ReadEntryText(ZipArchiveEntry entry)
  {
    using (Stream stream = entry.Open())
    using (StreamReader reader = new(stream, Encoding.UTF8))
    {
      return reader.ReadToEnd();
    }
  }

  private static ReadOnlyMemory<byte> PrepareText(ReadOnlyMemory<byte> original)
  {
    // UTF8Encoding.GetBytes never writes a BOM (only GetPreamble does): prepend it explicitly.
    byte[] body = Encoding.UTF8.GetBytes(DecodeText(original));
    byte[] withBom = [.. Encoding.UTF8.GetPreamble(), .. body];
    return withBom;
  }

  private static string DecodeText(ReadOnlyMemory<byte> original)
  {
    try
    {
      ReadOnlySpan<byte> header = original.Span;
      if (header.StartsWith(Utf16LittleEndianBom))
      {
        return new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true).GetString(original[2..].Span);
      }

      if (header.StartsWith(Utf16BigEndianBom))
      {
        return new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true).GetString(original[2..].Span);
      }

      ReadOnlyMemory<byte> withoutBom = header.StartsWith(Utf8Bom) ? original[3..] : original;
      string text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(withoutBom.Span);
      if (text.Contains('\0', StringComparison.Ordinal))
      {
        throw new IngestionRejectedException(ConversionLimits.TextEncodingMessage);
      }

      return text;
    }
    catch (DecoderFallbackException ex)
    {
      throw new IngestionRejectedException(ConversionLimits.TextEncodingMessage, ex);
    }
  }

  private static MemoryStream AsStream(ReadOnlyMemory<byte> bytes) =>
    MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> segment) && segment.Array is not null
      ? new MemoryStream(segment.Array, segment.Offset, segment.Count, writable: false)
      : new MemoryStream(bytes.ToArray(), writable: false);
}