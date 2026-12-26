namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// The field names of the OpenSearch index. It holds two kinds of documents, told apart by
/// <see cref="EntryKindField"/> (SEARCH-24): one per sheet, which carries what search needs from its bundle (its id,
/// document number and access tokens), and one entry per bundle, which holds the bundle's fields, every distinct value
/// of its sheets' and files' fields, and all its page texts (<see cref="BundleTextField"/>).
/// </summary>
public static class OpenSearchFields
{
  /// <summary>The document id, <c>bundleId!sheetId</c> or <c>bundleId!bundle</c> (see <see cref="OpenSearchDocumentIds"/>).</summary>
  public const string IdField = "id";

  /// <summary>What a document stands for: <see cref="EntryKindSheet"/> or <see cref="EntryKindBundle"/>. Every request must filter on it.</summary>
  public const string EntryKindField = "entry_kind";

  /// <summary><see cref="EntryKindField"/> value of a sheet's document.</summary>
  public const string EntryKindSheet = "sheet";

  /// <summary><see cref="EntryKindField"/> value of a bundle's entry.</summary>
  public const string EntryKindBundle = "bundle";

  /// <summary>
  /// The texts of all pages of a bundle, one value per page in page order, on the bundle's entry only; analyzed like
  /// <see cref="PageTextField"/>. Pages are <see cref="OpenSearchMapping.PageGap"/> positions apart, so a phrase never
  /// matches across a page break. Left out of the stored <c>_source</c>: snippets come from the sheets.
  /// </summary>
  public const string BundleTextField = "bundle_text";

  /// <summary>The bundle's document number, copied onto every sheet of the bundle.</summary>
  public const string DocNumberField = "doc_number";

  /// <summary>The bundle's title (POC-5), analyzed like <see cref="PageTextField"/>. Sorting uses <see cref="SortTitleField"/>.</summary>
  public const string TitleField = "title";

  /// <summary>
  /// What a title sort orders by (UI-30): the bundle's title, else the file's title, else the file name
  /// (<see cref="Core.Search.SortTitle"/>), as a keyword normalized by <see cref="OpenSearchMapping.SortNormalizer"/>.
  /// </summary>
  public const string SortTitleField = "sort_title";

  /// <summary>What an author sort orders by (UI-30): the file author, as a keyword normalized by <see cref="OpenSearchMapping.SortNormalizer"/>.</summary>
  public const string SortAuthorField = "sort_author";

  /// <summary>The original's short file type label (UI-30), e.g. <c>PDF</c> (<see cref="Core.Ingestion.ContentTypes.ShortLabel"/>); left out for an unknown type.</summary>
  public const string FileTypeField = "file_type";

  /// <summary>
  /// How many sheets the bundle had when the sheet was indexed (UI-30), the same on every sheet of the
  /// bundle. A change to a bundle's set of sheets re-indexes the bundle (a <c>BundleIndexed</c> message).
  /// </summary>
  public const string PageCountField = "page_count";

  /// <summary>The bundle's document type id (POC-5); names are resolved by the API, so a rename re-indexes nothing.</summary>
  public const string DocumentTypeField = "document_type";

  /// <summary>
  /// The bundle's status id (WORK-1). Its name and category are resolved by the API, so renaming a status or moving it to
  /// another category re-indexes nothing.
  /// </summary>
  public const string StatusField = "status";

  /// <summary>The principal id of the user or group the bundle is assigned to (WORK-1).</summary>
  public const string AssignedToField = "assigned_to";

  /// <summary>The bundle's document date (WORK-1), a plain day: no time zone ever shifts it.</summary>
  public const string DocumentDateField = "document_date";

  /// <summary>The bundle's due date (WORK-1), a plain day.</summary>
  public const string DueDateField = "due_date";

  /// <summary>The bundle's expiry date (WORK-1), a plain day.</summary>
  public const string ExpiresDateField = "expires_date";

  /// <summary>The bundle's tag ids (POC-5, several values).</summary>
  public const string TagsField = "tags";

  /// <summary>The text of a sheet's page (every sheet whose text is known), analyzed as English.</summary>
  public const string PageTextField = "page_text";

  /// <summary>
  /// The values of the barcodes on the sheet's page (ING-8), each once and without its type; left out when there are none.
  /// A value matches as a whole or by its beginning (<c>INV-27*</c>), ignoring case, never by a part from its middle: a web
  /// address in a QR code would otherwise make its words match every page with such a code.
  /// </summary>
  public const string BarcodesField = "barcodes";

  /// <summary>Where <see cref="PageTextField"/> came from: <see cref="TextSourceTextLayer"/> or <see cref="TextSourceOcr"/> (ING-3).</summary>
  public const string TextSourceField = "text_source";

  /// <summary><see cref="TextSourceField"/> value for text from a PDF page's text layer.</summary>
  public const string TextSourceTextLayer = "text_layer";

  /// <summary><see cref="TextSourceField"/> value for text read by OCR.</summary>
  public const string TextSourceOcr = "ocr";

  /// <summary>The sheet's source file id.</summary>
  public const string SourceFileIdField = "source_file_id";

  /// <summary>The sheet's page or frame index in its source file.</summary>
  public const string SourceIndexField = "source_index";

  /// <summary>When the sheet was uploaded.</summary>
  public const string UploadedAtField = "uploaded_at";

  /// <summary>The principal id (GUID) of whoever uploaded the sheet.</summary>
  public const string UploadedByField = "uploaded_by";

  /// <summary>The original file's name, analyzed by <see cref="OpenSearchMapping.FileNameAnalyzer"/>.</summary>
  public const string FileNameField = "file_name";

  /// <summary>The file name's lowercase extension without the dot.</summary>
  public const string FileExtField = "file_ext";

  /// <summary>The original file's content type.</summary>
  public const string ContentTypeField = "content_type";

  /// <summary>The original file's size in bytes.</summary>
  public const string FileSizeField = "file_size";

  /// <summary>The file's title metadata.</summary>
  public const string FileTitleField = "file_title";

  /// <summary>The file's author metadata.</summary>
  public const string FileAuthorField = "file_author";

  /// <summary>The file's subject metadata.</summary>
  public const string FileSubjectField = "file_subject";

  /// <summary>The file's keywords (several values).</summary>
  public const string FileKeywordsField = "file_keywords";

  /// <summary>When the file was created, from its metadata.</summary>
  public const string FileCreatedField = "file_created";

  /// <summary>When the file was last modified, from its metadata.</summary>
  public const string FileModifiedField = "file_modified";

  /// <summary>The application that created the file.</summary>
  public const string FileCreatorAppField = "file_creator_app";

  /// <summary>Every file metadata pair as <c>key=value</c> (several values, exact).</summary>
  public const string FileMetaField = "file_meta";

  /// <summary>Every file metadata value as words (several values).</summary>
  public const string FileMetaTextField = "file_meta_text";

  /// <summary>The sheet's sparse position in its bundle.</summary>
  public const string PositionField = "position";

  /// <summary>The sheet's id (the <c>id</c> field is <c>bundleId!sheetId</c>).</summary>
  public const string SheetIdField = "sheet_id";

  /// <summary>
  /// The bundle's read tokens, copied onto each of its sheets (D8). The search's access filter matches
  /// them, so a change to a bundle's ACL must re-index its sheets (a <c>BundleIndexed</c> message).
  /// </summary>
  public const string AccessTokensField = "access_tokens";

  /// <summary>The sheet's bundle id; also the routing value and the collapse field.</summary>
  public const string BundleIdField = "bundle_id";
}