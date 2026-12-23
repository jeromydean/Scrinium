using System.Globalization;

namespace Scrinium.Core.Models;

/// <summary>The title people see for a bundle (TITLE-1): the title a person set, else a fallback from its first file.</summary>
public static class BundleTitle
{
  /// <summary>
  /// Returns the stored title when it isn't blank, else the file's own title when it isn't blank, else
  /// "Document 10423 · Invoice.pdf", else "Document 10423" when there is no file name.
  /// </summary>
  /// <param name="title">The title a person set on the bundle, or <c>null</c>.</param>
  /// <param name="fileTitle">The first file's title from its metadata, or <c>null</c>.</param>
  /// <param name="documentNumber">The bundle's document number.</param>
  /// <param name="fileName">The first file's name, or <c>null</c>.</param>
  public static string Display(string? title, string? fileTitle, long documentNumber, string? fileName)
  {
    if (!string.IsNullOrWhiteSpace(title))
    {
      return title.Trim();
    }

    if (!string.IsNullOrWhiteSpace(fileTitle))
    {
      return fileTitle.Trim();
    }

    string number = string.Format(CultureInfo.InvariantCulture, "Document {0}", documentNumber);
    return string.IsNullOrWhiteSpace(fileName) ? number : number + " · " + fileName;
  }
}