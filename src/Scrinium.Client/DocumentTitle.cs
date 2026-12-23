using System.Globalization;

namespace Scrinium.Client;

/// <summary>Formats the title people see for a bundle, from its document number.</summary>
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
  /// Returns a search result's title (TITLE-1's fallback without a stored title): the file's own
  /// title when it isn't blank, else "Document 10423 · Invoice.pdf", else "Document 10423" when the
  /// file name is missing.
  /// </summary>
  /// <param name="fileTitle">The file's title from its metadata, or <c>null</c>.</param>
  /// <param name="documentNumber">The bundle's document number, or <c>null</c>.</param>
  /// <param name="fileName">The file name, or <c>null</c>.</param>
  public static string ForResult(string? fileTitle, long? documentNumber, string? fileName)
  {
    if (!string.IsNullOrWhiteSpace(fileTitle))
    {
      return fileTitle.Trim();
    }

    return string.IsNullOrWhiteSpace(fileName) ? For(documentNumber) : For(documentNumber) + " · " + fileName;
  }

  /// <summary><c>true</c> when <see cref="ForResult"/> uses the file's own title.</summary>
  public static bool HasFileTitle(string? fileTitle) => !string.IsNullOrWhiteSpace(fileTitle);

  /// <summary>
  /// Returns a document tab's title (UI-14): "10423 · Lease agreement" with the file's own title, else
  /// "10423 · Invoice.pdf" with the file name, else "Document 10423".
  /// </summary>
  /// <param name="documentNumber">The bundle's document number.</param>
  /// <param name="fileTitle">The first file's title, or <c>null</c>.</param>
  /// <param name="fileName">The first file's name, or <c>null</c>.</param>
  public static string ForTab(long documentNumber, string? fileTitle, string? fileName)
  {
    string number = documentNumber.ToString(CultureInfo.InvariantCulture);
    if (!string.IsNullOrWhiteSpace(fileTitle))
    {
      return number + " · " + fileTitle.Trim();
    }

    return string.IsNullOrWhiteSpace(fileName) ? For(documentNumber) : number + " · " + fileName;
  }
}