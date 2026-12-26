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

  /// <summary>The types in groups (UI-46), as the API's facets count them; every type is in one group.</summary>
  public static IReadOnlyList<SearchFileTypeGroup> Groups { get; } =
  [
    Group("pdf", "PDF", "PDF"),
    Group("word", "Word and text", "DOC", "DOCX", "RTF", "ODT", "TXT"),
    Group("excel", "Excel", "XLS", "XLSX", "ODS"),
    Group("powerpoint", "PowerPoint", "PPT", "PPTX", "ODP"),
    Group("images", "Images", "JPEG", "PNG", "TIFF"),
  ];

  private static SearchFileTypeGroup Group(string key, string label, params string[] types) =>
    new(key, label, types.Select(t => All.Single(f => f.Label == t)).ToList());
}