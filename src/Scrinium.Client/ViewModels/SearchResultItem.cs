using System.Globalization;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>One row of the result list.</summary>
/// <param name="Title">The bundle's title, e.g. "Document 10423" (see <see cref="DocumentTitle"/>).</param>
/// <param name="Detail">The page and file name, e.g. "Page 1 · Invoice.pdf" (just "Page 1" without a file name).</param>
/// <param name="SheetId">The sheet's id (kept for opening it later).</param>
/// <param name="RootId">The bundle's root sheet id (kept for browsing the bundle later).</param>
public sealed record SearchResultItem(string Title, string Detail, Guid SheetId, Guid RootId)
{
  /// <summary>Creates the row for a search hit.</summary>
  public static SearchResultItem From(SearchHit hit)
  {
    ArgumentNullException.ThrowIfNull(hit);

    return new SearchResultItem(
      DocumentTitle.For(hit.DocumentNumber),
      DescribeDetail(hit),
      hit.SheetId,
      hit.RootId);
  }

  /// <summary>Returns the row's detail line for a hit: "Page &lt;n&gt; · &lt;file name&gt;".</summary>
  public static string DescribeDetail(SearchHit hit)
  {
    ArgumentNullException.ThrowIfNull(hit);

    string page = string.Format(CultureInfo.InvariantCulture, "Page {0}", hit.SequenceNumber + 1);
    return string.IsNullOrWhiteSpace(hit.FileName)
      ? page
      : string.Format(CultureInfo.InvariantCulture, "{0} · {1}", page, hit.FileName);
  }
}