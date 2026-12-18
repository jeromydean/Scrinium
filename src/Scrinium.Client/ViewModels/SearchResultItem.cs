using System.Globalization;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One row of the result list.</summary>
/// <param name="Title">The bundle's name, or "(unnamed)".</param>
/// <param name="Detail">The page, e.g. "Page 1".</param>
/// <param name="SheetId">The sheet's id (kept for opening it later).</param>
/// <param name="RootId">The bundle's root sheet id (kept for browsing the bundle later).</param>
public sealed record SearchResultItem(string Title, string Detail, Guid SheetId, Guid RootId)
{
  /// <summary>The title shown for a bundle without a name.</summary>
  public const string UnnamedTitle = "(unnamed)";

  /// <summary>Creates the row for a search hit.</summary>
  public static SearchResultItem From(SearchHit hit)
  {
    ArgumentNullException.ThrowIfNull(hit);

    return new SearchResultItem(
      hit.RootName ?? UnnamedTitle,
      string.Format(CultureInfo.InvariantCulture, "Page {0}", hit.SequenceNumber + 1),
      hit.SheetId,
      hit.RootId);
  }
}