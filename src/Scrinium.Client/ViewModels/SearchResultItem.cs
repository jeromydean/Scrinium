using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One row of the result list: the matching sheet's thumbnail, the bundle's title, the facts line
/// and the snippet. The thumbnail arrives after the row is shown.
/// </summary>
public sealed partial class SearchResultItem : ObservableObject
{
  /// <summary>Creates a row.</summary>
  /// <param name="title">The bundle's title, e.g. "Document 10423" (see <see cref="DocumentTitle"/>).</param>
  /// <param name="detail">The facts line, e.g. "Page 1 · Invoice.pdf · Uploaded 1 Dec 2026".</param>
  /// <param name="sheetId">The matching sheet's id.</param>
  /// <param name="bundleId">The bundle's id.</param>
  /// <param name="accessibleName">The screen reader label; <c>null</c> for "title, detail".</param>
  /// <param name="snippet">The snippet's parts, whitespace already collapsed; <c>null</c> for none.</param>
  /// <param name="contentType">The source file's content type, e.g. "application/pdf"; <c>null</c> when unknown.</param>
  public SearchResultItem(
    string title,
    string detail,
    Guid sheetId,
    Guid bundleId,
    string? accessibleName = null,
    IReadOnlyList<SnippetPart>? snippet = null,
    string? contentType = null)
  {
    ArgumentNullException.ThrowIfNull(title);
    ArgumentNullException.ThrowIfNull(detail);
    Title = title;
    Detail = detail;
    SheetId = sheetId;
    BundleId = bundleId;
    AccessibleName = accessibleName ?? string.Format(CultureInfo.InvariantCulture, "{0}, {1}", title, detail);
    Snippet = snippet ?? [];
    ContentType = contentType;
  }

  /// <summary>The bundle's title, e.g. "Document 10423".</summary>
  public string Title { get; }

  /// <summary>The facts: page, file name and upload day, e.g. "Page 3 · Invoice.pdf · Uploaded 1 Dec 2026".</summary>
  public string Detail { get; }

  /// <summary>The matching sheet's id (opened by the viewer, and the thumbnail shown).</summary>
  public Guid SheetId { get; }

  /// <summary>The bundle's id (opened by the viewer).</summary>
  public Guid BundleId { get; }

  /// <summary>The screen reader label, e.g. "Document 10423, page 3, Invoice.pdf, uploaded 1 December 2026".</summary>
  public string AccessibleName { get; }

  /// <summary>The page text around the match, in parts; empty when the page text didn't match.</summary>
  public IReadOnlyList<SnippetPart> Snippet { get; }

  /// <summary>The source file's content type, e.g. "application/pdf"; <c>null</c> when unknown.</summary>
  public string? ContentType { get; }

  /// <summary><c>true</c> when <see cref="Snippet"/> has text.</summary>
  public bool HasSnippet => Snippet.Count > 0;

  /// <summary>The thumbnail's image bytes; <c>null</c> until loaded or when loading failed.</summary>
  [ObservableProperty]
  public partial byte[]? Image { get; internal set; }

  /// <summary><c>true</c> when the thumbnail could not be loaded.</summary>
  [ObservableProperty]
  public partial bool HasFailed { get; internal set; }

  /// <summary>Creates the row for a search hit.</summary>
  /// <param name="hit">The hit.</param>
  /// <param name="zone">The time zone the upload day is taken in (the computer's local zone).</param>
  public static SearchResultItem From(SearchHit hit, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(zone);

    return new SearchResultItem(
      DocumentTitle.For(hit.DocumentNumber),
      DescribeDetail(hit, zone),
      hit.SheetId,
      hit.BundleId,
      DescribeAccessibleName(hit, zone),
      CollapseSnippet(hit.Snippet),
      hit.ContentType);
  }

  /// <summary>
  /// Returns the facts line: "Page &lt;n&gt; · &lt;file name&gt; · Uploaded &lt;d MMM yyyy&gt;". A missing
  /// page number, file name or upload time drops that part.
  /// </summary>
  public static string DescribeDetail(SearchHit hit, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(zone);

    List<string> parts = [];
    if (hit.PageNumber is int page)
    {
      parts.Add(string.Format(CultureInfo.InvariantCulture, "Page {0}", page));
    }

    if (!string.IsNullOrWhiteSpace(hit.FileName))
    {
      parts.Add(hit.FileName);
    }

    if (UploadDay(hit, zone) is DateTime day)
    {
      parts.Add("Uploaded " + day.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
    }

    return string.Join(" · ", parts);
  }

  /// <summary>
  /// Returns the screen reader label: "Document &lt;n&gt;, page &lt;n&gt;, &lt;file name&gt;, uploaded
  /// &lt;d MMMM yyyy&gt;". A missing page number, file name or upload time drops that part.
  /// </summary>
  public static string DescribeAccessibleName(SearchHit hit, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(zone);

    List<string> parts = [DocumentTitle.For(hit.DocumentNumber)];
    if (hit.PageNumber is int page)
    {
      parts.Add(string.Format(CultureInfo.InvariantCulture, "page {0}", page));
    }

    if (!string.IsNullOrWhiteSpace(hit.FileName))
    {
      parts.Add(hit.FileName);
    }

    if (UploadDay(hit, zone) is DateTime day)
    {
      parts.Add("uploaded " + day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture));
    }

    return string.Join(", ", parts);
  }

  /// <summary>
  /// Collapses every run of whitespace (newlines included) to one space, across the parts too, and
  /// trims the ends. Parts left empty are dropped; match flags are kept.
  /// </summary>
  /// <param name="parts">The snippet's parts, or <c>null</c>.</param>
  public static IReadOnlyList<SnippetPart> CollapseSnippet(IReadOnlyList<SnippetPart>? parts)
  {
    if (parts is null || parts.Count == 0)
    {
      return [];
    }

    List<SnippetPart> result = new(parts.Count);
    bool lastWasSpace = true; // Drops leading whitespace.
    foreach (SnippetPart part in parts)
    {
      StringBuilder text = new(part.Text.Length);
      foreach (char c in part.Text)
      {
        if (char.IsWhiteSpace(c))
        {
          if (!lastWasSpace)
          {
            text.Append(' ');
            lastWasSpace = true;
          }
        }
        else
        {
          text.Append(c);
          lastWasSpace = false;
        }
      }

      if (text.Length > 0)
      {
        result.Add(new SnippetPart(text.ToString(), part.Match));
      }
    }

    // Trailing whitespace: trim the last part, and drop it if nothing is left.
    if (result.Count > 0 && result[^1].Text.EndsWith(' '))
    {
      SnippetPart last = result[^1];
      string trimmed = last.Text.TrimEnd(' ');
      result.RemoveAt(result.Count - 1);
      if (trimmed.Length > 0)
      {
        result.Add(last with { Text = trimmed });
      }
    }

    return result;
  }

  private static DateTime? UploadDay(SearchHit hit, TimeZoneInfo zone) =>
    hit.UploadedAt is DateTimeOffset uploadedAt ? TimeZoneInfo.ConvertTime(uploadedAt, zone).DateTime : null;
}