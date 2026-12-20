using System.Globalization;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// Maps one sheet's <see cref="SheetIndexEntry"/> to its Solr document: the sheet's own fields, its
/// bundle's document number, its upload facts, and its original file's name, type, size and metadata.
/// Fields without a value are left out.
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

    Sheet sheet = entry.Sheet;
    SourceFile file = entry.OriginalFile;
    Dictionary<string, object> document = new()
    {
      { SolrQuery.IdField, sheet.Id.Value.ToString() },
      { SolrQuery.DocTypeField, SheetDocType },
      { SolrQuery.RootIdField, sheet.RootId.Value.ToString() },
      { SolrQuery.IsRootField, sheet.IsRoot },
      { SolrQuery.SequenceNumberField, sheet.SequenceNumber },
      { SolrQuery.SourceFileIdField, sheet.SourceFileId.Value.ToString() },
      { SolrQuery.SourceIndexField, sheet.SourceIndex },
      { SolrQuery.FileNameField, file.FileName },
      { SolrQuery.ContentTypeField, file.ContentType },
      { SolrQuery.FileSizeField, file.SizeBytes },
    };

    // Every sheet carries the number: a sheet changes bundle only by promote, demote or append, and
    // each of those re-indexes it.
    if (entry.DocumentNumber is long documentNumber)
    {
      document.Add(SolrQuery.DocNumberField, documentNumber);
    }

    if (sheet.IsRoot)
    {
      // Only roots carry tokens; children are filtered through their root (the root join).
      document.Add(SolrQuery.AccessTokensField, sheet.AllowedAccessTokens.ToArray());
    }

    if (sheet.UploadedAt is DateTimeOffset uploadedAt)
    {
      document.Add(SolrQuery.UploadedAtField, FormatDate(uploadedAt));
    }

    if (sheet.UploadedBy is not null)
    {
      document.Add(SolrQuery.UploadedByField, sheet.UploadedBy);
    }

    if (sheet.PageText is not null)
    {
      // Null means "not extracted yet": leave the field out rather than index an empty page. The
      // highlight markers are removed so a snippet's markers can only come from Solr.
      document.Add(SolrQuery.PageTextField, SearchSnippet.StripMarkers(sheet.PageText));
    }

    if (FileExtension(file.FileName) is string extension)
    {
      document.Add(SolrQuery.FileExtField, extension);
    }

    AddMetadata(document, entry.Metadata);
    return document;
  }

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

  private static string FormatDate(DateTimeOffset value) =>
    value.ToUniversalTime().ToString(SolrDateFormat, CultureInfo.InvariantCulture);
}