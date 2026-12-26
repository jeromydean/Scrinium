using System.Globalization;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Maps one sheet's <see cref="SheetIndexEntry"/> to its OpenSearch document, filed under its bundle
/// (<see cref="OpenSearchDocumentIds.ForSheet(Core.ValueObjects.Identity, Core.ValueObjects.Identity)"/>): the
/// sheet's own fields, its page text and where it came from, its barcodes' values, its bundle's id, document number and read
/// tokens (<see cref="OpenSearchFields.AccessTokensField"/>, which the access filter matches), its upload
/// facts, its bundle's title, type, status, assignee, dates, tags and page count, its original file's name, type, size and metadata,
/// and the values the sorts use (<c>sort_title</c>, <c>sort_author</c>, <c>file_type</c>, UI-30). Fields
/// without a value are left out.
/// </summary>
public static class OpenSearchSheetDocument
{
  // What the date fields are written as: ISO 8601 in UTC, to the millisecond.
  private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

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
      { OpenSearchFields.IdField, OpenSearchDocumentIds.ForSheet(sheet.BundleId, sheet.Id) },
      { OpenSearchFields.EntryKindField, OpenSearchFields.EntryKindSheet },
      { OpenSearchFields.SheetIdField, sheet.Id.Value.ToString() },
      { OpenSearchFields.BundleIdField, sheet.BundleId.Value.ToString() },
      { OpenSearchFields.PositionField, sheet.Position },

      // Every sheet carries its bundle's number, so a search by number needs no join. A bundle keeps
      // its number for life, and a sheet that moves is re-indexed anyway.
      { OpenSearchFields.DocNumberField, entry.DocumentNumber },
      { OpenSearchFields.UploadedAtField, FormatDate(sheet.UploadedAt) },
      { OpenSearchFields.UploadedByField, sheet.UploadedBy.Value.ToString() },
      { OpenSearchFields.SourceFileIdField, sheet.SourceFileId.Value.ToString() },
      { OpenSearchFields.SourceIndexField, sheet.SourceIndex },
      { OpenSearchFields.FileNameField, file.FileName },
      { OpenSearchFields.ContentTypeField, file.ContentType },
      { OpenSearchFields.FileSizeField, file.SizeBytes },

      // The access filter matches these (D8); an ACL change re-indexes the bundle's sheets.
      { OpenSearchFields.AccessTokensField, entry.AccessTokens.ToArray() },
    };

    if (sheet.PageText is not null)
    {
      // Null means "not extracted yet": leave the field out rather than index an empty page. The
      // highlight markers are removed so a snippet's markers can only come from the highlighter.
      document.Add(OpenSearchFields.PageTextField, SearchSnippet.StripMarkers(sheet.PageText));
      document.Add(OpenSearchFields.TextSourceField, TextSourceValue(sheet.PageTextSource));
    }

    if (sheet.Barcodes.Count > 0)
    {
      document.Add(OpenSearchFields.BarcodesField, sheet.Barcodes.Select(b => b.Value).Distinct(StringComparer.Ordinal).ToArray());
    }

    if (FileExtension(file.FileName) is string extension)
    {
      document.Add(OpenSearchFields.FileExtField, extension);
    }

    // The bundle's properties (POC-5), as ids for type and tags; a property change re-indexes the bundle's sheets.
    if (!string.IsNullOrWhiteSpace(entry.Title))
    {
      document.Add(OpenSearchFields.TitleField, entry.Title);
    }

    if (entry.DocumentTypeId is { } typeId)
    {
      document.Add(OpenSearchFields.DocumentTypeField, typeId.Value.ToString());
    }

    if (entry.TagIds is { Count: > 0 } tagIds)
    {
      document.Add(OpenSearchFields.TagsField, tagIds.Select(t => t.Value.ToString()).ToArray());
    }

    if (entry.StatusId is { } statusId)
    {
      document.Add(OpenSearchFields.StatusField, statusId.Value.ToString());
    }

    if (entry.AssignedToId is { } assigneeId)
    {
      document.Add(OpenSearchFields.AssignedToField, assigneeId.Value.ToString());
    }

    AddDay(document, OpenSearchFields.DocumentDateField, entry.DocumentDate);
    AddDay(document, OpenSearchFields.DueDateField, entry.DueDate);
    AddDay(document, OpenSearchFields.ExpiresDateField, entry.ExpiresDate);

    if (entry.PageCount is int pageCount)
    {
      document.Add(OpenSearchFields.PageCountField, pageCount);
    }

    AddSortValues(document, entry, file);
    AddMetadata(document, entry.Metadata);
    return document;
  }

  /// <summary>Returns the <c>text_source</c> value of a page text's source.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="source"/> is null or unknown.</exception>
  public static string TextSourceValue(PageTextSource? source) => source switch
  {
    PageTextSource.TextLayer => OpenSearchFields.TextSourceTextLayer,
    PageTextSource.Ocr => OpenSearchFields.TextSourceOcr,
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

  private static void AddDay(Dictionary<string, object> document, string field, DateOnly? day)
  {
    if (day is { } value)
    {
      document.Add(field, value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
  }

  // The values the sorts order by (UI-30); each is left out when blank, so it sorts last.
  private static void AddSortValues(Dictionary<string, object> document, SheetIndexEntry entry, SourceFile file)
  {
    string? fileTitle = entry.Metadata.FirstOrDefault(m => m.Key == FileMetadataKeys.Title)?.Value;
    if (SortTitle.For(entry.Title, fileTitle, file.FileName) is string sortTitle)
    {
      document.Add(OpenSearchFields.SortTitleField, sortTitle);
    }

    string? author = entry.Metadata.FirstOrDefault(m => m.Key == FileMetadataKeys.Author)?.Value;
    if (SortTitle.Key(author) is string sortAuthor)
    {
      document.Add(OpenSearchFields.SortAuthorField, sortAuthor);
    }

    if (ContentTypes.ShortLabel(file.ContentType) is string fileType)
    {
      document.Add(OpenSearchFields.FileTypeField, fileType);
    }
  }

  private static void AddMetadata(Dictionary<string, object> document, IReadOnlyList<MetadataEntry> metadata)
  {
    if (metadata.Count == 0)
    {
      return;
    }

    AddFirst(document, OpenSearchFields.FileTitleField, metadata, FileMetadataKeys.Title);
    AddFirst(document, OpenSearchFields.FileAuthorField, metadata, FileMetadataKeys.Author);
    AddFirst(document, OpenSearchFields.FileSubjectField, metadata, FileMetadataKeys.Subject);
    AddFirst(document, OpenSearchFields.FileCreatorAppField, metadata, FileMetadataKeys.CreatorApp);
    AddFirstDate(document, OpenSearchFields.FileCreatedField, metadata, FileMetadataKeys.Created);
    AddFirstDate(document, OpenSearchFields.FileModifiedField, metadata, FileMetadataKeys.Modified);

    string[] keywords = metadata.Where(m => m.Key == FileMetadataKeys.Keyword).Select(m => m.Value).ToArray();
    if (keywords.Length > 0)
    {
      document.Add(OpenSearchFields.FileKeywordsField, keywords);
    }

    document.Add(OpenSearchFields.FileMetaField, metadata.Select(m => MetadataPairs.Encode(m.Key, m.Value)).ToArray());
    document.Add(OpenSearchFields.FileMetaTextField, metadata.Select(m => m.Value).ToArray());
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

  /// <summary>Formats a time as the index's date fields take it: ISO 8601 in UTC, to the millisecond.</summary>
  public static string FormatDate(DateTimeOffset value) =>
    value.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture);
}