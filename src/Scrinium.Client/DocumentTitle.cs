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
}