namespace Scrinium.Client.Api;

/// <summary>
/// The file types the search's filter panel offers. The one list of them: add a row here when the
/// server accepts a new format.
/// </summary>
public static class SearchFileTypes
{
  /// <summary>Every file type, in the order the panel shows them.</summary>
  public static IReadOnlyList<SearchFileType> All { get; } =
  [
    new SearchFileType("PDF", "application/pdf"),
    new SearchFileType("JPEG", "image/jpeg"),
    new SearchFileType("PNG", "image/png"),
    new SearchFileType("TIFF", "image/tiff"),
    new SearchFileType("DOC", "application/msword"),
    new SearchFileType("DOCX", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
    new SearchFileType("RTF", "application/rtf"),
    new SearchFileType("ODT", "application/vnd.oasis.opendocument.text"),
    new SearchFileType("TXT", "text/plain"),
    new SearchFileType("XLS", "application/vnd.ms-excel"),
    new SearchFileType("XLSX", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
    new SearchFileType("ODS", "application/vnd.oasis.opendocument.spreadsheet"),
    new SearchFileType("PPT", "application/vnd.ms-powerpoint"),
    new SearchFileType("PPTX", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
    new SearchFileType("ODP", "application/vnd.oasis.opendocument.presentation"),
  ];
}