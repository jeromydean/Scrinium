using System.Globalization;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Inspecting;

/// <summary>
/// Turns what the API says about a bundle into the inspector's words (UI-14): readable metadata names,
/// local dates, sizes, the text source line and the access sentence. Pure; times are shown in the given
/// time zone.
/// </summary>
public static class InspectorFormat
{
  /// <summary>How many metadata rows the Details panel shows; the file metadata window shows all.</summary>
  public const int MetadataRowsShown = 6;

  /// <summary>The Text tab's line for a page without text.</summary>
  public const string NoPageText = "This sheet has no text.";

  /// <summary>The Text tab's source line for text from the text layer.</summary>
  public const string FromTextLayer = "From the PDF's text layer";

  /// <summary>The Text tab's source line for text from OCR.</summary>
  public const string FromOcr = "From OCR";

  /// <summary>The Text tab's source line while the text isn't extracted.</summary>
  public const string NotExtracted = "Not extracted yet";

  /// <summary>The date format of the inspector, e.g. "12 Jun 2024, 09:14".</summary>
  public const string DateFormat = "d MMM yyyy, HH:mm";

  // The stored key of a file's author, as the index has it.
  private const string AuthorKey = "author";

  // The barcode types by their API names (ING-8).
  private static readonly Dictionary<string, string> BarcodeTypeNames = new(StringComparer.Ordinal)
  {
    ["code128"] = "Code 128",
    ["code39"] = "Code 39",
    ["code93"] = "Code 93",
    ["codabar"] = "Codabar",
    ["ean13"] = "EAN-13",
    ["ean8"] = "EAN-8",
    ["upc_a"] = "UPC-A",
    ["upc_e"] = "UPC-E",
    ["data_bar"] = "GS1 DataBar",
    ["itf14"] = "ITF-14",
    ["itf"] = "ITF",
    ["qr"] = "QR code",
    ["micro_qr"] = "Micro QR code",
    ["rectangular_micro_qr"] = "rMQR code",
    ["data_matrix"] = "Data Matrix",
    ["pdf417"] = "PDF417",
    ["micro_pdf417"] = "MicroPDF417",
    ["aztec"] = "Aztec code",
    ["maxi_code"] = "MaxiCode",
  };

  // The well-known keys (FileMetadataKeys) first, in their order, then other common ones.
  private static readonly (string Key, string Name)[] KnownKeys =
  [
    ("title", "Title"),
    (AuthorKey, "Author"),
    ("subject", "Subject"),
    ("keyword", "Keywords"),
    ("created", "Created"),
    ("modified", "Modified"),
    ("creator_app", "Creator tool"),
    ("pdf.producer", "Producer"),
    ("pdf.pdfversion", "PDF version"),
    ("xmptpg.npages", "Pages"),
    ("dc.language", "Language"),
    ("dc.publisher", "Publisher"),
    ("extended-properties.company", "Company"),
    ("extended-properties.application", "Application"),
    ("meta.last-author", "Last saved by"),
    ("tiff.make", "Camera make"),
    ("tiff.model", "Camera model"),
  ];

  private static readonly char[] LineBreaks = ['\r', '\n', '\t'];

  private static readonly HashSet<string> DateKeys = new(StringComparer.Ordinal) { "created", "modified" };

  /// <summary>Returns a readable name for a barcode type ("data_matrix" → "Data Matrix"); an unknown one is shown as it is.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="type"/> is null.</exception>
  public static string BarcodeType(string type)
  {
    ArgumentNullException.ThrowIfNull(type);
    return BarcodeTypeNames.GetValueOrDefault(type, type);
  }

  /// <summary>Returns a readable name for a stored key ("creator_app" → "Creator tool"); an unknown key stays as stored.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
  public static string KeyName(string key)
  {
    ArgumentNullException.ThrowIfNull(key);
    foreach ((string known, string name) in KnownKeys)
    {
      if (known == key)
      {
        return name;
      }
    }

    return key;
  }

  /// <summary>Formats a date in the inspector's format in <paramref name="zone"/>, e.g. "12 Jun 2024, 09:14".</summary>
  /// <exception cref="ArgumentNullException"><paramref name="zone"/> is null.</exception>
  public static string Date(DateTimeOffset value, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(zone);
    return TimeZoneInfo.ConvertTime(value, zone).ToString(DateFormat, CultureInfo.InvariantCulture);
  }

  /// <summary>
  /// Returns the File metadata rows: one per key in the order of its first pair (the well-known keys come
  /// first, as stored), repeated keys joined with ", ", dates of the well-known date keys in local time.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <remarks>Each author filters the search when clicked (UI-46).</remarks>
  public static IReadOnlyList<InspectorRow> MetadataRows(IEnumerable<MetadataPair> pairs, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(pairs);
    List<MetadataPair> all = pairs.ToList();
    return FileMetadataRows(string.Empty, all, zone)
      .Select(r => r.Key == AuthorKey ? InspectorRow.Of(r.Name, AuthorParts(all)) : new InspectorRow(r.Name, r.Value))
      .ToList();
  }

  private static List<DetailPart> AuthorParts(IEnumerable<MetadataPair> pairs)
  {
    List<DetailPart> parts = [];
    foreach (string author in pairs.Where(p => p.Key == AuthorKey).Select(p => p.Value))
    {
      if (parts.Count > 0)
      {
        parts.Add(new DetailPart(", "));
      }

      parts.Add(new DetailPart(author, FilterLink.ForAuthor(author)));
    }

    return parts;
  }

  /// <summary>Returns a file's rows of the file metadata window (UI-42): as <see cref="MetadataRows"/>, with the file and the stored key.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IReadOnlyList<FileMetadataRow> FileMetadataRows(string fileName, IEnumerable<MetadataPair> pairs, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(fileName);
    ArgumentNullException.ThrowIfNull(pairs);
    ArgumentNullException.ThrowIfNull(zone);

    List<string> order = [];
    Dictionary<string, List<string>> values = new(StringComparer.Ordinal);
    foreach (MetadataPair pair in pairs)
    {
      if (!values.TryGetValue(pair.Key, out List<string>? list))
      {
        list = [];
        values[pair.Key] = list;
        order.Add(pair.Key);
      }

      list.Add(FormatValue(pair.Key, pair.Value, zone));
    }

    return order.Select(key => new FileMetadataRow(fileName, KeyName(key), string.Join(", ", values[key]), key)).ToList();
  }

  /// <summary>Returns the link that opens the file metadata window: "Show all 14 keys", or "Open file metadata" when the panel shows them all.</summary>
  public static string MetadataLinkText(int count, bool allShown) =>
    allShown ? "Open file metadata" : string.Format(CultureInfo.InvariantCulture, "Show all {0} keys", count);

  /// <summary>Returns <paramref name="value"/> on one line: every run of line breaks and tabs becomes one space.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
  public static string OneLine(string value)
  {
    ArgumentNullException.ThrowIfNull(value);
    return string.Join(' ', value.Split(LineBreaks, StringSplitOptions.RemoveEmptyEntries));
  }

  /// <summary>Formats a size: "512 bytes", "1 byte", "2.4 MB", "88 KB".</summary>
  public static string Size(long bytes)
  {
    if (bytes < 1024)
    {
      return bytes == 1 ? "1 byte" : string.Format(CultureInfo.InvariantCulture, "{0} bytes", bytes);
    }

    double kb = bytes / 1024d;
    if (kb < 1024)
    {
      return string.Format(CultureInfo.InvariantCulture, "{0:0} KB", kb);
    }

    double mb = kb / 1024d;
    return mb < 1024
      ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", mb)
      : string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB", mb / 1024d);
  }

  /// <summary>Returns a file's line: "Lease.pdf · 2.4 MB".</summary>
  /// <exception cref="ArgumentNullException"><paramref name="file"/> is null.</exception>
  public static string FileLine(BundleFile file)
  {
    ArgumentNullException.ThrowIfNull(file);
    return file.FileName + " · " + Size(file.SizeBytes);
  }

  /// <summary>
  /// Returns the Uploaded line in pieces: "19 Dec 2026, 09:00 by you" or "… by Dana Smith", where the uploader filters the
  /// search when clicked (UI-46); "… by someone else" when the name isn't known.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IReadOnlyList<DetailPart> Uploaded(BundleDetails details, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(details);
    string? name = details.IsCreatedByYou ? "you" : string.IsNullOrWhiteSpace(details.CreatedByName) ? null : details.CreatedByName;
    string by = Date(details.CreatedAt, zone) + " by ";
    return name is not null && details.CreatedById is Guid id
      ? [new DetailPart(by), new DetailPart(name, new FilterLink(SearchFilterKind.UploadedBy, name, id.ToString(), details.IsCreatedByYou))]
      : [new DetailPart(by + (name ?? "someone else"))];
  }

  /// <summary>Returns the Text source line: "Text layer: 10 sheets · OCR: 2 sheets · Not extracted yet: 1 sheet", or "No text yet".</summary>
  /// <exception cref="ArgumentNullException"><paramref name="counts"/> is null.</exception>
  public static string TextSources(PageTextCounts counts)
  {
    ArgumentNullException.ThrowIfNull(counts);
    List<string> parts = [];
    if (counts.TextLayer > 0)
    {
      parts.Add("Text layer: " + Pages(counts.TextLayer));
    }

    if (counts.Ocr > 0)
    {
      parts.Add("OCR: " + Pages(counts.Ocr));
    }

    if (counts.Pending > 0)
    {
      parts.Add("Not extracted yet: " + Pages(counts.Pending));
    }

    return parts.Count == 0 ? "No text yet" : string.Join(" · ", parts);
  }

  /// <summary>Returns the header's status line: "Text: 10 sheets text layer, 2 OCR, 1 not extracted yet", or "Text: none yet".</summary>
  /// <exception cref="ArgumentNullException"><paramref name="counts"/> is null.</exception>
  public static string StatusLine(PageTextCounts counts)
  {
    ArgumentNullException.ThrowIfNull(counts);
    List<string> parts = [];
    if (counts.TextLayer > 0)
    {
      parts.Add(Pages(counts.TextLayer) + " text layer");
    }

    if (counts.Ocr > 0)
    {
      parts.Add(parts.Count == 0 ? Pages(counts.Ocr) + " OCR" : counts.Ocr.ToString(CultureInfo.InvariantCulture) + " OCR");
    }

    if (counts.Pending > 0)
    {
      parts.Add(parts.Count == 0 ? Pages(counts.Pending) + " not extracted yet" : counts.Pending.ToString(CultureInfo.InvariantCulture) + " not extracted yet");
    }

    return "Text: " + (parts.Count == 0 ? "none yet" : string.Join(", ", parts));
  }

  /// <summary>
  /// Returns the access sentence: "Shared with 1 person and 2 groups". Kinds without entries are
  /// left out; no entries gives "No access entries".
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="access"/> is null.</exception>
  public static string AccessSentence(AccessSummary access)
  {
    ArgumentNullException.ThrowIfNull(access);
    List<string> parts = [];
    AddCount(parts, access.People, "person", "people");
    AddCount(parts, access.Groups, "group", "groups");
    AddCount(parts, access.Roles, "role", "roles");
    AddCount(parts, access.Other, "other entry", "other entries");
    if (parts.Count == 0)
    {
      return "No access entries";
    }

    string list = parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
    return "Shared with " + list;
  }

  /// <summary>Returns the Text tab's source line for a page text's source.</summary>
  public static string TextSource(string? source) => source switch
  {
    SheetText.TextLayerSource => FromTextLayer,
    SheetText.OcrSource => FromOcr,
    _ => NotExtracted,
  };

  private static string Pages(int count) =>
    count == 1 ? "1 sheet" : string.Format(CultureInfo.InvariantCulture, "{0} sheets", count);

  private static void AddCount(List<string> parts, int count, string one, string many)
  {
    if (count > 0)
    {
      parts.Add(count == 1 ? "1 " + one : string.Format(CultureInfo.InvariantCulture, "{0} {1}", count, many));
    }
  }

  private static string FormatValue(string key, string value, TimeZoneInfo zone) =>
    DateKeys.Contains(key)
      && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date)
      ? Date(date, zone)
      : value;
}