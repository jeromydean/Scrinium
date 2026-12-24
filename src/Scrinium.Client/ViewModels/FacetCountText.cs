using System.Globalization;

namespace Scrinium.Client.ViewModels;

/// <summary>How a filter option's count reads (POC-6): <c>N0</c> in the current culture, beside the option and in its accessible name.</summary>
public static class FacetCountText
{
  /// <summary>The count beside an option ("1,284"), or empty while it is unknown.</summary>
  public static string Of(long? count) => count is long value ? value.ToString("N0", CultureInfo.CurrentCulture) : string.Empty;

  /// <summary>"1 document" or "1,284 documents".</summary>
  public static string Documents(long count) =>
    count == 1 ? "1 document" : string.Format(CultureInfo.CurrentCulture, "{0:N0} documents", count);

  /// <summary>
  /// An option's label for its accessible name: "Contract, 402 documents," with a count, else just "Contract", so a
  /// name such as "{0} document type filter" reads "Contract, 402 documents, document type filter".
  /// </summary>
  public static string AccessibleLabel(string label, long? count) =>
    count is long value ? label + ", " + Documents(value) + "," : label;
}