using System.Globalization;

namespace Scrinium.Client;

/// <summary>
/// Formats the title people see for a bundle (TITLE-1): the title a person set, else its first file's own title,
/// else its document number and file name.
/// </summary>
public static class DocumentTitle
{
  /// <summary>
  /// Returns <c>Document 10423</c> for a number, or <c>Document ?</c> when the number is unknown.
  /// </summary>
  /// <param name="documentNumber">The bundle's document number, or <c>null</c>.</param>
  public static string For(long? documentNumber) =>
    documentNumber is long number
      ? string.Format(CultureInfo.InvariantCulture, "Document {0}", number)
      : "Document ?";

  /// <summary>
  /// Returns a search result's title: the stored title when it isn't blank, else the file's own title when it
  /// isn't blank, else "Document 10423 · Invoice.pdf", else "Document 10423" when the file name is missing.
  /// </summary>
  /// <param name="title">The title a person set on the bundle, or <c>null</c>.</param>
  /// <param name="fileTitle">The file's title from its metadata, or <c>null</c>.</param>
  /// <param name="documentNumber">The bundle's document number, or <c>null</c>.</param>
  /// <param name="fileName">The file name, or <c>null</c>.</param>
  public static string ForResult(string? title, string? fileTitle, long? documentNumber, string? fileName)
  {
    if (OwnTitle(title, fileTitle) is { } own)
    {
      return own;
    }

    return string.IsNullOrWhiteSpace(fileName) ? For(documentNumber) : For(documentNumber) + " · " + fileName;
  }

  /// <summary>
  /// Returns a result's title in the table view (UI-30): the stored title when it isn't blank, else the file's own
  /// title, else the file name, else "Document 10423". The number has its own column, so it isn't repeated, and
  /// this is the text the server's title sort orders by.
  /// </summary>
  /// <param name="title">The title a person set on the bundle, or <c>null</c>.</param>
  /// <param name="fileTitle">The file's title from its metadata, or <c>null</c>.</param>
  /// <param name="fileName">The file name, or <c>null</c>.</param>
  /// <param name="documentNumber">The bundle's document number, or <c>null</c>.</param>
  public static string ForTable(string? title, string? fileTitle, string? fileName, long? documentNumber) =>
    OwnTitle(title, fileTitle)
    ?? (string.IsNullOrWhiteSpace(fileName) ? For(documentNumber) : fileName.Trim());

  /// <summary><c>true</c> when <see cref="ForResult"/> uses a title (stored or the file's own) rather than the number and file name.</summary>
  public static bool HasTitle(string? title, string? fileTitle) => OwnTitle(title, fileTitle) is not null;

  /// <summary>
  /// Returns a document tab's title (UI-14): "10423 · Signed lease" with a stored title, else "10423 · Lease
  /// agreement" with the file's own title, else "10423 · Invoice.pdf" with the file name, else "Document 10423".
  /// </summary>
  /// <param name="documentNumber">The bundle's document number.</param>
  /// <param name="title">The title a person set, or <c>null</c>.</param>
  /// <param name="fileTitle">The first file's title, or <c>null</c>.</param>
  /// <param name="fileName">The first file's name, or <c>null</c>.</param>
  public static string ForTab(long documentNumber, string? title, string? fileTitle, string? fileName)
  {
    string number = documentNumber.ToString(CultureInfo.InvariantCulture);
    if (OwnTitle(title, fileTitle) is { } own)
    {
      return number + " · " + own;
    }

    return string.IsNullOrWhiteSpace(fileName) ? For(documentNumber) : number + " · " + fileName;
  }

  private static string? OwnTitle(string? title, string? fileTitle) =>
    !string.IsNullOrWhiteSpace(title) ? title.Trim()
    : !string.IsNullOrWhiteSpace(fileTitle) ? fileTitle.Trim()
    : null;
}