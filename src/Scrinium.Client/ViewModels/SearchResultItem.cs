using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One row of the result list: the matching sheet's thumbnail, the type badge, the title, the
/// document number, the facts line and the snippet. The thumbnail arrives while the row is on screen.
/// </summary>
public sealed partial class SearchResultItem : ObservableObject
{
  /// <summary>Creates a row.</summary>
  /// <param name="title">The title, e.g. "Lease agreement" or "Document 10423 · Invoice.pdf" (see <see cref="DocumentTitle.ForResult"/>).</param>
  /// <param name="detail">The facts line, e.g. "Page 1 · Alex Morgan · Uploaded 1 Dec 2026".</param>
  /// <param name="sheetId">The matching sheet's id.</param>
  /// <param name="bundleId">The bundle's id.</param>
  /// <param name="accessibleName">The screen reader label; <c>null</c> for "title, detail".</param>
  /// <param name="snippet">The snippet's parts, whitespace already collapsed; <c>null</c> for none.</param>
  /// <param name="contentType">The source file's content type, e.g. "application/pdf"; <c>null</c> when unknown.</param>
  /// <param name="documentNumber">The bundle's document number; <c>null</c> when unknown.</param>
  public SearchResultItem(
    string title,
    string detail,
    Guid sheetId,
    Guid bundleId,
    string? accessibleName = null,
    IReadOnlyList<SnippetPart>? snippet = null,
    string? contentType = null,
    long? documentNumber = null)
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
    DocumentNumber = documentNumber;
    TypeLabel = FileTypeLabel(contentType);
  }

  /// <summary>The title, e.g. "Lease agreement" or "Document 10423 · Invoice.pdf".</summary>
  public string Title { get; }

  /// <summary>The facts: page, file name (unless the title has it), author and upload day.</summary>
  public string Detail { get; }

  /// <summary>The matching sheet's id (opened by the viewer, and the thumbnail shown).</summary>
  public Guid SheetId { get; }

  /// <summary>The bundle's id (opened by the viewer).</summary>
  public Guid BundleId { get; }

  /// <summary>The screen reader label, e.g. "Lease agreement, PDF, document 10423, page 3, Invoice.pdf, Alex Morgan, uploaded 1 December 2026".</summary>
  public string AccessibleName { get; }

  /// <summary>The page text around the match, in parts; empty when the page text didn't match.</summary>
  public IReadOnlyList<SnippetPart> Snippet { get; }

  /// <summary>The source file's content type, e.g. "application/pdf"; <c>null</c> when unknown.</summary>
  public string? ContentType { get; }

  /// <summary>The bundle's document number; <c>null</c> when unknown.</summary>
  public long? DocumentNumber { get; }

  /// <summary>"No. 10423"; empty when the number is unknown.</summary>
  public string DocumentNumberText =>
    DocumentNumber is long number ? string.Format(CultureInfo.InvariantCulture, "No. {0}", number) : string.Empty;

  /// <summary>The type badge's text, e.g. "PDF" or "DOCX"; <c>null</c> when the type is unknown.</summary>
  public string? TypeLabel { get; }

  /// <summary><c>true</c> when <see cref="TypeLabel"/> is set.</summary>
  public bool HasTypeLabel => TypeLabel is not null;

  /// <summary><c>true</c> when <see cref="Snippet"/> has text.</summary>
  public bool HasSnippet => Snippet.Count > 0;

  /// <summary>The thumbnail's image bytes; <c>null</c> while the row is off screen, loading, or when loading failed.</summary>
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
      DocumentTitle.ForResult(hit.FileTitle, hit.DocumentNumber, hit.FileName),
      DescribeDetail(hit, zone),
      hit.SheetId,
      hit.BundleId,
      DescribeAccessibleName(hit, zone),
      CollapseSnippet(hit.Snippet),
      hit.ContentType,
      hit.DocumentNumber);
  }

  /// <summary>
  /// Returns the type badge's text for a content type, from <see cref="SearchFileTypes.All"/> (e.g.
  /// "PDF", "DOCX"); <c>null</c> for a missing or unknown type. Parameters such as "; charset=" are ignored.
  /// </summary>
  public static string? FileTypeLabel(string? contentType)
  {
    if (string.IsNullOrWhiteSpace(contentType))
    {
      return null;
    }

    string mediaType = contentType.Split(';')[0].Trim();
    return SearchFileTypes.All.FirstOrDefault(t => string.Equals(t.ContentType, mediaType, StringComparison.OrdinalIgnoreCase))?.Label;
  }

  /// <summary>
  /// Returns the facts line: "Page &lt;n&gt; · &lt;file name&gt; · &lt;author&gt; · Uploaded &lt;d MMM yyyy&gt;".
  /// The file name is left out when the title already shows it (no file title); a missing part is dropped.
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

    if (DocumentTitle.HasFileTitle(hit.FileTitle) && !string.IsNullOrWhiteSpace(hit.FileName))
    {
      parts.Add(hit.FileName);
    }

    if (!string.IsNullOrWhiteSpace(hit.FileAuthor))
    {
      parts.Add(hit.FileAuthor.Trim());
    }

    if (UploadDay(hit, zone) is DateTime day)
    {
      parts.Add("Uploaded " + day.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
    }

    return string.Join(" · ", parts);
  }

  /// <summary>
  /// Returns the screen reader label: "&lt;title&gt;, &lt;type&gt;, document &lt;n&gt;, page &lt;n&gt;,
  /// &lt;file name&gt;, &lt;author&gt;, uploaded &lt;d MMMM yyyy&gt;". The document number and file name
  /// are left out when the title already holds them; a missing part is dropped.
  /// </summary>
  public static string DescribeAccessibleName(SearchHit hit, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(zone);

    bool hasFileTitle = DocumentTitle.HasFileTitle(hit.FileTitle);
    List<string> parts = [DocumentTitle.ForResult(hit.FileTitle, hit.DocumentNumber, hit.FileName)];
    if (FileTypeLabel(hit.ContentType) is string type)
    {
      parts.Add(type);
    }

    if (hasFileTitle && hit.DocumentNumber is long number)
    {
      parts.Add(string.Format(CultureInfo.InvariantCulture, "document {0}", number));
    }

    if (hit.PageNumber is int page)
    {
      parts.Add(string.Format(CultureInfo.InvariantCulture, "page {0}", page));
    }

    if (hasFileTitle && !string.IsNullOrWhiteSpace(hit.FileName))
    {
      parts.Add(hit.FileName);
    }

    if (!string.IsNullOrWhiteSpace(hit.FileAuthor))
    {
      parts.Add(hit.FileAuthor.Trim());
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