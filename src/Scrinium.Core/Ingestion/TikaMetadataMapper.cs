using System.Globalization;
using Scrinium.Core.Models;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Turns the raw metadata pairs Apache Tika reports for a file (<c>PUT /meta</c>) into Scrinium's pairs, before
/// <see cref="FileMetadataPolicy"/> (ING-5). The rules come from the spike in <c>docs/benchmarks/ING-5.md</c>.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>Keys that describe the parse rather than the file are dropped (<c>tk:*</c>, <c>Content-Type</c>, …; Tika 4.x names).</item>
/// <item>
/// The well-known keys (<see cref="FileMetadataKeys"/>) come first, in a fixed order, so the pair limit never cuts
/// them: <c>dc:title</c> → title, <c>dc:creator</c> → author, the PDF Info Subject (<c>pdf:docinfo:subject</c>) or else
/// the <c>dc:subject</c> value that isn't the keywords → subject, <c>meta:keyword</c> split at <c>,</c> and <c>;</c>
/// → keyword, <c>dcterms:created</c> / <c>dcterms:modified</c> → created / modified (as UTC, <see cref="FileMetadataKeys.DateFormat"/>),
/// <c>xmp:CreatorTool</c> → creator_app. A date that doesn't parse stays under its raw key.
/// </item>
/// <item>
/// Tika repeats values under <c>pdf:docinfo:*</c>, <c>xmp:*</c>, <c>*:x-default</c>, <c>dc:subject</c> and
/// <c>dc:description</c>. Such a pair is dropped when its value equals the value of another kept pair.
/// </item>
/// <item>Every other key keeps its name with <c>:</c> turned into <c>.</c>, in input order. A repeated (key, value) pair is dropped.</item>
/// </list>
/// </remarks>
public static class TikaMetadataMapper
{
  private const string DcTitle = "dc:title";
  private const string DcCreator = "dc:creator";
  private const string DcSubject = "dc:subject";
  private const string DcDescription = "dc:description";
  private const string MetaKeyword = "meta:keyword";
  private const string DocinfoSubject = "pdf:docinfo:subject";
  private const string XmpDcSubject = "xmp:dc:subject";
  private const string DctermsCreated = "dcterms:created";
  private const string DctermsModified = "dcterms:modified";
  private const string XmpCreatorTool = "xmp:CreatorTool";

  private static readonly char[] KeywordSeparators = [',', ';'];

  // Tika 4.x names (OPS-6, docs/benchmarks/ING-5.md "Re-run on Tika 4.3.0").
  private static readonly HashSet<string> DroppedKeys = new(StringComparer.OrdinalIgnoreCase)
  {
    "Content-Type",
    "Content-Length",
    "Content-Encoding",
    "dc:format",
    "pdf:chars-per-page",
    "pdf:unmapped-unicode-chars-per-page",
    "pdf:total-unmapped-unicode-chars",
    "pdf:overall-percentage-unmapped-unicode-chars",
    "pdf:ocr-page-count",
    "pdf:annotation-types",
    "pdf:eof-offsets",
    "zip:detector-zip-file-opened",
  };

  // tk: is Tika's own bookkeeping (parser names, parse time, detected types, exceptions).
  private static readonly string[] DroppedPrefixes = ["tk:", "access-permission:"];

  private static readonly string[] EchoPrefixes = ["pdf:docinfo:", "xmp:"];

  /// <summary>Maps Tika's pairs.</summary>
  /// <param name="raw">Tika's (key, value) pairs; a key may repeat, one pair per value.</param>
  /// <returns>The mapped pairs: the well-known ones first, then the rest in input order.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="raw"/> is null.</exception>
  public static IReadOnlyList<MetadataEntry> Map(IEnumerable<MetadataEntry> raw)
  {
    ArgumentNullException.ThrowIfNull(raw);

    List<MetadataEntry> pairs = [];
    foreach (MetadataEntry? entry in raw)
    {
      if (entry?.Key is null || string.IsNullOrWhiteSpace(entry.Value) || IsDropped(entry.Key))
      {
        continue;
      }

      pairs.Add(new MetadataEntry(entry.Key, entry.Value.Trim()));
    }

    // Keys used to fill a well-known key; their raw values also count as "kept" for the echo rule.
    HashSet<string> consumed = new(StringComparer.OrdinalIgnoreCase) { DcTitle, DcCreator, MetaKeyword, XmpCreatorTool };
    List<MetadataEntry> known = [];

    AddAll(known, FileMetadataKeys.Title, ValuesOf(pairs, DcTitle));
    AddAll(known, FileMetadataKeys.Author, ValuesOf(pairs, DcCreator));

    List<string> keywordStrings = ValuesOf(pairs, MetaKeyword);
    List<string> keywords = SplitKeywords(keywordStrings);
    AddAll(known, FileMetadataKeys.Subject, SubjectsOf(pairs, keywordStrings, keywords));
    AddAll(known, FileMetadataKeys.Keyword, keywords);

    AddDate(known, consumed, pairs, DctermsCreated, FileMetadataKeys.Created);
    AddDate(known, consumed, pairs, DctermsModified, FileMetadataKeys.Modified);
    AddAll(known, FileMetadataKeys.CreatorApp, ValuesOf(pairs, XmpCreatorTool));

    List<MetadataEntry> rest = pairs.Where(p => !consumed.Contains(p.Key)).ToList();

    HashSet<string> keptValues = new(StringComparer.Ordinal);
    keptValues.UnionWith(known.Select(p => p.Value));
    keptValues.UnionWith(pairs.Where(p => consumed.Contains(p.Key)).Select(p => p.Value));
    keptValues.UnionWith(rest.Where(p => !IsEcho(p.Key)).Select(p => p.Value));

    List<MetadataEntry> result = new(known);
    HashSet<(string Key, string Value)> seen = new(known.Select(p => (p.Key, p.Value)));
    foreach (MetadataEntry pair in rest)
    {
      if (IsEcho(pair.Key) && keptValues.Contains(pair.Value))
      {
        continue;
      }

      MetadataEntry renamed = new(pair.Key.Replace(':', '.'), pair.Value);
      if (seen.Add((renamed.Key, renamed.Value)))
      {
        result.Add(renamed);
      }
    }

    return result;
  }

  private static bool IsDropped(string key) =>
    DroppedKeys.Contains(key) || DroppedPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

  private static bool IsEcho(string key) =>
    EchoPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
    || key.EndsWith(":x-default", StringComparison.OrdinalIgnoreCase)
    || string.Equals(key, DcSubject, StringComparison.OrdinalIgnoreCase)
    || string.Equals(key, DcDescription, StringComparison.OrdinalIgnoreCase);

  private static List<string> ValuesOf(List<MetadataEntry> pairs, string key) =>
    pairs.Where(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).ToList();

  private static void AddAll(List<MetadataEntry> known, string key, IEnumerable<string> values)
  {
    foreach (string value in values)
    {
      MetadataEntry entry = new(key, value);
      if (!known.Contains(entry))
      {
        known.Add(entry);
      }
    }
  }

  private static List<string> SplitKeywords(List<string> keywordStrings)
  {
    List<string> keywords = [];
    foreach (string text in keywordStrings)
    {
      foreach (string part in text.Split(KeywordSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
      {
        if (!keywords.Contains(part, StringComparer.Ordinal))
        {
          keywords.Add(part);
        }
      }
    }

    return keywords;
  }

  // PDF: the Info dictionary's Subject. Office: Tika puts the Subject and the keyword string together in dc:subject,
  // so the subject is the dc:subject value that isn't the keywords. When XMP lists dc:subject (the keywords, for a
  // PDF without an Info Subject), dc:subject holds no subject.
  private static IEnumerable<string> SubjectsOf(List<MetadataEntry> pairs, List<string> keywordStrings, List<string> keywords)
  {
    List<string> docinfo = ValuesOf(pairs, DocinfoSubject);
    if (docinfo.Count > 0)
    {
      return docinfo;
    }

    if (ValuesOf(pairs, XmpDcSubject).Count > 0)
    {
      return [];
    }

    return ValuesOf(pairs, DcSubject)
      .Where(value => !keywordStrings.Contains(value, StringComparer.Ordinal) && !keywords.Contains(value, StringComparer.Ordinal));
  }

  private static void AddDate(List<MetadataEntry> known, HashSet<string> consumed, List<MetadataEntry> pairs, string tikaKey, string key)
  {
    List<string> values = ValuesOf(pairs, tikaKey);
    List<string> dates = [];
    foreach (string value in values)
    {
      if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date))
      {
        // Kept under the raw key; the indexer ignores a well-known date it can't read, so don't pretend.
        return;
      }

      dates.Add(date.ToUniversalTime().ToString(FileMetadataKeys.DateFormat, CultureInfo.InvariantCulture));
    }

    consumed.Add(tikaKey);
    AddAll(known, key, dates);
  }
}