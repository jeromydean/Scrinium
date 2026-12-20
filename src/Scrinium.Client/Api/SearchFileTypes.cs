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
  ];
}