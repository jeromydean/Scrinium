using System.Globalization;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// Maps one sheet's <see cref="SheetIndexEntry"/> to its Solr document, filed under its bundle
/// (<see cref="SolrDocumentIds.ForSheet(Core.ValueObjects.Identity, Core.ValueObjects.Identity)"/>): the
/// sheet's own fields, its page text and where it came from, its bundle's id and document number, its upload facts, and its original file's
/// name, type, size and metadata. It carries a copy of its bundle's tokens in <c>access_tokens</c>
/// (<see cref="SolrQuery.SheetAccessTokensField"/>), never in <c>allowed_access_tokens</c>, which the
/// access filter joins from: search access still comes from the bundle document. Fields without a value
/// are left out.
/// </summary>
public static class SolrSheetDocument
{
  /// <summary><c>doc_type</c> value for sheets.</summary>
  public const string SheetDocType = "sheet";

  // What Solr's pdate fields accept and return: ISO 8601 in UTC.
  private const string SolrDateFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

  private const string MetadataDateFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

  /// <summary>Builds the field dictionary for <paramref name="entry"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entry"/> or one of its parts is null.</exception>
  /// <exception cref="ArgumentException">A metadata key breaks the <see cref="MetadataKey"/> rules.</exception>
  public static Dictionary<string, object> From(SheetIndexEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    ArgumentNullException.ThrowIfNull(entry.Sheet);
    ArgumentNullException.ThrowIfNull(entry.OriginalFile);
    ArgumentNullException.ThrowIfNull(entry.Metadata);
    ArgumentNullException.ThrowIfNull(entry.AccessTokens);

    Sheet sheet = entry.Sheet;
    SourceFile file = entry.OriginalFile;
    Dictionary<string, object> document = new()
    {
      { SolrQuery.IdField, SolrDocumentIds.ForSheet(sheet.BundleId, sheet.Id) },
      { SolrQuery.DocTypeField, SheetDocType },
      { SolrQuery.SheetIdField, sheet.Id.Value.ToString() },
      { SolrQuery.BundleIdField, sheet.BundleId.Value.ToString() },
      { SolrQuery.PositionField, sheet.Position },

      // Every sheet carries its bundle's number, so a search by number needs no join. A bundle keeps
      // its number for life, and a sheet that moves is re-indexed anyway.
      { SolrQuery.DocNumberField, entry.DocumentNumber },
      { SolrQuery.UploadedAtField, FormatDate(sheet.UploadedAt) },
      { SolrQuery.UploadedByField, sheet.UploadedBy },
      { SolrQuery.SourceFileIdField, sheet.SourceFileId.Value.ToString() },
      { SolrQuery.SourceIndexField, sheet.SourceIndex },
      { SolrQuery.FileNameField, file.FileName },
      { SolrQuery.ContentTypeField, file.ContentType },
      { SolrQuery.FileSizeField, file.SizeBytes },

      // A copy for the sheet-level filter of D8; never allowed_access_tokens (see SheetAccessTokensField).
      { SolrQuery.SheetAccessTokensField, entry.AccessTokens.ToArray() },
    };

    if (sheet.PageText is not null)
    {
      // Null means "not extracted yet": leave the field out rather than index an empty page. The
      // highlight markers are removed so a snippet's markers can only come from Solr.
      document.Add(SolrQuery.PageTextField, SearchSnippet.StripMarkers(sheet.PageText));
      document.Add(SolrQuery.TextSourceField, TextSourceValue(sheet.PageTextSource));
    }

    if (FileExtension(file.FileName) is string extension)
    {
      document.Add(SolrQuery.FileExtField, extension);
    }

    AddMetadata(document, entry.Metadata);
    return document;
  }

  /// <summary>Returns the <c>text_source</c> value of a page text's source.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="source"/> is null or unknown.</exception>
  public static string TextSourceValue(PageTextSource? source) => source switch
  {
    PageTextSource.TextLayer => SolrQuery.TextSourceTextLayer,
    PageTextSource.Ocr => SolrQuery.TextSourceOcr,
    _ => throw new ArgumentOutOfRangeException(nameof(source), source, "A page text needs a known source."),
  };

  /// <summary>
  /// Returns the lowercase extension of <paramref name="fileName"/> without the dot (the part after the
  /// last dot), or <c>null</c> when there is none.
  /// </summary>
  public static string? FileExtension(string? fileName)
  {
    if (string.IsNullOrEmpty(fileName))
    {
      return null;
    }

    int dot = fileName.LastIndexOf('.');
    return dot < 0 || dot == fileName.Length - 1 ? null : fileName[(dot + 1)..].ToLowerInvariant();
  }

  private static void AddMetadata(Dictionary<string, object> document, IReadOnlyList<MetadataEntry> metadata)
  {
    if (metadata.Count == 0)
    {
      return;
    }

    AddFirst(document, SolrQuery.FileTitleField, metadata, FileMetadataKeys.Title);
    AddFirst(document, SolrQuery.FileAuthorField, metadata, FileMetadataKeys.Author);
    AddFirst(document, SolrQuery.FileSubjectField, metadata, FileMetadataKeys.Subject);
    AddFirst(document, SolrQuery.FileCreatorAppField, metadata, FileMetadataKeys.CreatorApp);
    AddFirstDate(document, SolrQuery.FileCreatedField, metadata, FileMetadataKeys.Created);
    AddFirstDate(document, SolrQuery.FileModifiedField, metadata, FileMetadataKeys.Modified);

    string[] keywords = metadata.Where(m => m.Key == FileMetadataKeys.Keyword).Select(m => m.Value).ToArray();
    if (keywords.Length > 0)
    {
      document.Add(SolrQuery.FileKeywordsField, keywords);
    }

    document.Add(SolrQuery.FileMetaField, metadata.Select(m => MetadataPairs.Encode(m.Key, m.Value)).ToArray());
    document.Add(SolrQuery.FileMetaTextField, metadata.Select(m => m.Value).ToArray());
  }

  private static void AddFirst(Dictionary<string, object> document, string field, IReadOnlyList<MetadataEntry> metadata, string key)
  {
    MetadataEntry? first = metadata.FirstOrDefault(m => m.Key == key);
    if (first is not null)
    {
      document.Add(field, first.Value);
    }
  }

  // A value that isn't an ISO 8601 UTC date is left out of the typed field; it stays in file_meta.
  private static void AddFirstDate(Dictionary<string, object> document, string field, IReadOnlyList<MetadataEntry> metadata, string key)
  {
    MetadataEntry? first = metadata.FirstOrDefault(m => m.Key == key);
    if (first is not null
      && DateTimeOffset.TryParseExact(first.Value, MetadataDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset date))
    {
      document.Add(field, FormatDate(date));
    }
  }

  /// <summary>Formats a time as Solr's <c>pdate</c> fields take it: ISO 8601 in UTC, to the millisecond.</summary>
  public static string FormatDate(DateTimeOffset value) =>
    value.ToUniversalTime().ToString(SolrDateFormat, CultureInfo.InvariantCulture);
}