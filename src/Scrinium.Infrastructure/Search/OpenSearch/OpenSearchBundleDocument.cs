using System.Collections;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Search;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// Maps a <see cref="BundleIndexEntry"/> to the bundle's own document (SEARCH-24), filed under
/// <see cref="OpenSearchDocumentIds.ForBundle"/>. It holds the bundle's fields once, every distinct value its sheets'
/// documents have for the other fields (in page order, so the first is the first page's), and the page texts in
/// <see cref="OpenSearchFields.BundleTextField"/>. <c>sheet_id</c> and <c>position</c> are the first page's: a bundle
/// found by its title or a filter opens there.
/// </summary>
/// <remarks>
/// A bundle can hold several files, but sorts by one value: its title, else the first file title there is, else the first
/// file name; the first author there is; and the first file's type.
/// </remarks>
public static class OpenSearchBundleDocument
{
  // The same on every sheet of a bundle, or (the last two) taken from the first page.
  private static readonly string[] FirstSheetFields =
  [
    OpenSearchFields.BundleIdField,
    OpenSearchFields.DocNumberField,
    OpenSearchFields.TitleField,
    OpenSearchFields.DocumentTypeField,
    OpenSearchFields.TagsField,
    OpenSearchFields.StatusField,
    OpenSearchFields.AssignedToField,
    OpenSearchFields.DocumentDateField,
    OpenSearchFields.DueDateField,
    OpenSearchFields.ExpiresDateField,
    OpenSearchFields.PageCountField,
    OpenSearchFields.AccessTokensField,
    OpenSearchFields.SheetIdField,
    OpenSearchFields.PositionField,
  ];

  // Each distinct value of any sheet.
  private static readonly string[] CollectedFields =
  [
    OpenSearchFields.UploadedAtField,
    OpenSearchFields.UploadedByField,
    OpenSearchFields.SourceFileIdField,
    OpenSearchFields.TextSourceField,
    OpenSearchFields.BarcodesField,
    OpenSearchFields.FileNameField,
    OpenSearchFields.FileExtField,
    OpenSearchFields.ContentTypeField,
    OpenSearchFields.FileSizeField,
    OpenSearchFields.FileTitleField,
    OpenSearchFields.FileAuthorField,
    OpenSearchFields.FileSubjectField,
    OpenSearchFields.FileKeywordsField,
    OpenSearchFields.FileCreatedField,
    OpenSearchFields.FileModifiedField,
    OpenSearchFields.FileCreatorAppField,
    OpenSearchFields.FileMetaField,
    OpenSearchFields.FileMetaTextField,
  ];

  /// <summary>Builds the field dictionary for <paramref name="entry"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
  /// <exception cref="ArgumentException">The entry has no sheets.</exception>
  public static Dictionary<string, object> From(BundleIndexEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    if (entry.Sheets.Count == 0)
    {
      throw new ArgumentException("A bundle without sheets has no index entry.", nameof(entry));
    }

    List<Dictionary<string, object>> sheets = entry.Sheets.Select(OpenSearchSheetDocument.From).ToList();
    Dictionary<string, object> document = new()
    {
      { OpenSearchFields.IdField, OpenSearchDocumentIds.ForBundle(entry.BundleId) },
      { OpenSearchFields.EntryKindField, OpenSearchFields.EntryKindBundle },
    };
    foreach (string field in FirstSheetFields)
    {
      if (sheets[0].TryGetValue(field, out object? value))
      {
        document.Add(field, value);
      }
    }

    foreach (string field in CollectedFields)
    {
      object[] values = Collect(sheets, field);
      if (values.Length > 0)
      {
        document.Add(field, values);
      }
    }

    object[] pages = sheets.Select(s => s.GetValueOrDefault(OpenSearchFields.PageTextField)).OfType<object>().ToArray();
    if (pages.Length > 0)
    {
      document.Add(OpenSearchFields.BundleTextField, pages);
    }

    AddSortValues(document, entry);
    return document;
  }

  // The distinct values, first seen first; a sheet's own value may be a list (keywords, metadata).
  private static object[] Collect(List<Dictionary<string, object>> sheets, string field) =>
    sheets
      .Select(s => s.GetValueOrDefault(field))
      .OfType<object>()
      .SelectMany(v => v is IEnumerable list and not string ? list.Cast<object>() : [v])
      .Distinct()
      .ToArray();

  private static void AddSortValues(Dictionary<string, object> document, BundleIndexEntry entry)
  {
    SheetIndexEntry first = entry.Sheets[0];
    if (SortTitle.For(first.Title, FirstMetadata(entry, FileMetadataKeys.Title), first.OriginalFile.FileName) is string sortTitle)
    {
      document.Add(OpenSearchFields.SortTitleField, sortTitle);
    }

    if (SortTitle.Key(FirstMetadata(entry, FileMetadataKeys.Author)) is string sortAuthor)
    {
      document.Add(OpenSearchFields.SortAuthorField, sortAuthor);
    }

    if (ContentTypes.ShortLabel(first.OriginalFile.ContentType) is string fileType)
    {
      document.Add(OpenSearchFields.FileTypeField, fileType);
    }
  }

  // The same value the collected field lists first, so a row shows what it was sorted by.
  private static string? FirstMetadata(BundleIndexEntry entry, string key) =>
    entry.Sheets
      .Select(s => s.Metadata.FirstOrDefault(m => m.Key == key)?.Value)
      .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}