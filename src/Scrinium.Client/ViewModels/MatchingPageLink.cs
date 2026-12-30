using System.Globalization;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One clickable page number in a result row's "Matches on sheets 3, 7, 9 and 4 more" (UI-18): a click
/// opens the document at that page.
/// </summary>
/// <param name="BundleId">The bundle.</param>
/// <param name="SheetId">The matching sheet.</param>
/// <param name="PageNumber">Its 1-based page number.</param>
/// <param name="Separator">The text after the number: ", ", " and " or empty.</param>
public sealed record MatchingPageLink(Guid BundleId, Guid SheetId, int PageNumber, string Separator)
{
  /// <summary>The page number as shown.</summary>
  public string Text => PageNumber.ToString(CultureInfo.InvariantCulture);

  /// <summary>The screen reader label, e.g. "Open sheet 7".</summary>
  public string AccessibleName => string.Format(CultureInfo.InvariantCulture, "Open sheet {0}", PageNumber);
}