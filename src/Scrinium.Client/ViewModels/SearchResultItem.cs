using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// One result: a row of the list (the matching sheet's thumbnail, the type badge, the title, the document number,
/// the facts line, the snippet and the matching pages, UI-18), a row of the table and a tile of the grid (UI-30).
/// The thumbnail arrives while the row or tile is on screen.
/// </summary>
public sealed partial class SearchResultItem : ObservableObject, IThumbnailTarget
{
  /// <summary>How many matching page numbers a row shows before "and 4 more".</summary>
  public const int ShownMatchingPages = 3;

  /// <summary>Creates a row.</summary>
  /// <param name="title">The title, e.g. "Lease agreement" or "Document 10423 · Invoice.pdf" (see <see cref="DocumentTitle.ForResult"/>).</param>
  /// <param name="detail">The facts line, e.g. "Page 1 · Alex Morgan · Uploaded 1 Dec 2026".</param>
  /// <param name="sheetId">The matching sheet's id.</param>
  /// <param name="bundleId">The bundle's id.</param>
  /// <param name="accessibleName">The screen reader label; <c>null</c> for "title, detail".</param>
  /// <param name="snippet">The snippet's parts, whitespace already collapsed; <c>null</c> for none.</param>
  /// <param name="contentType">The source file's content type, e.g. "application/pdf"; <c>null</c> when unknown.</param>
  /// <param name="documentNumber">The bundle's document number; <c>null</c> when unknown.</param>
  /// <param name="matchingPages">The bundle's matching pages in page order (some or all of them); <c>null</c> for none.</param>
  /// <param name="matchingPageCount">How many sheets match in all; <c>null</c> for the number of <paramref name="matchingPages"/>.</param>
  /// <param name="documentTypeName">The document type's name (POC-5); <c>null</c> for none.</param>
  /// <param name="tags">The document's tag chips (POC-5); <c>null</c> for none.</param>
  public SearchResultItem(
    string title,
    string detail,
    Guid sheetId,
    Guid bundleId,
    string? accessibleName = null,
    IReadOnlyList<SnippetPart>? snippet = null,
    string? contentType = null,
    long? documentNumber = null,
    IReadOnlyList<MatchingPage>? matchingPages = null,
    long? matchingPageCount = null,
    string? documentTypeName = null,
    IReadOnlyList<TagChipItem>? tags = null)
  {
    ArgumentNullException.ThrowIfNull(title);
    ArgumentNullException.ThrowIfNull(detail);
    Title = title;
    Detail = detail;
    DetailParts = [new DetailPart(detail)];
    SheetId = sheetId;
    BundleId = bundleId;
    AccessibleName = accessibleName ?? string.Format(CultureInfo.InvariantCulture, "{0}, {1}", title, detail);
    Snippet = snippet ?? [];
    ContentType = contentType;
    DocumentNumber = documentNumber;
    TypeLabel = FileTypeLabel(contentType);
    MatchingPages = matchingPages ?? [];
    MatchingPageCount = Math.Max(matchingPageCount ?? MatchingPages.Count, MatchingPages.Count);
    MatchingPagesText = DescribeMatchingPages(MatchingPages.Select(p => p.PageNumber).ToList(), MatchingPageCount);
    MatchingPageLinks = LinksFor(bundleId, MatchingPages, MatchingPageCount);
    long more = MatchingPageCount - MatchingPageLinks.Count;
    MoreMatchingPagesText = more > 0 ? string.Format(CultureInfo.InvariantCulture, " and {0:N0} more", more) : string.Empty;
    MatchingPagesPrefix = MatchingPageCount == 1 ? "Matches on sheet " : "Matches on sheets ";
    DocumentTypeName = string.IsNullOrWhiteSpace(documentTypeName) ? null : documentTypeName;
    Tags = tags ?? [];
    TableTitle = title;
    UploadedText = string.Empty;
  }

  // The hit the row was made from, so a bulk change can redraw its facts (POC-5); null for a row made directly.
  private SearchHit? _hit;
  private TimeZoneInfo? _zone;
  private Func<Guid, string>? _accessTip;

  /// <summary>The document type's name (POC-5), shown in the facts line; <c>null</c> for none.</summary>
  [ObservableProperty]
  public partial string? DocumentTypeName { get; private set; }

  /// <summary>The document type's id (POC-5); <c>null</c> for none or when unknown.</summary>
  public Guid? DocumentTypeId => _hit?.DocumentType?.Id;

  /// <summary>The document's tag chips (POC-5), by name; clicking one filters search by it.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(HasTags))]
  public partial IReadOnlyList<TagChipItem> Tags { get; private set; }

  /// <summary>Whether the row's check box is ticked (UI-26).</summary>
  [ObservableProperty]
  public partial bool IsSelected { get; set; }

  /// <summary>The check box's screen reader label, e.g. "Select Lease agreement".</summary>
  public string SelectName => string.Format(CultureInfo.InvariantCulture, "Select {0}", Title);

  /// <summary>
  /// Shows a type and tags changed by a bulk action (POC-5) without searching again: the facts line, the chips and
  /// the screen reader label follow.
  /// </summary>
  /// <param name="documentType">The type now, or <c>null</c> for none.</param>
  /// <param name="tags">The tags now.</param>
  /// <exception cref="ArgumentNullException"><paramref name="tags"/> is null.</exception>
  public void ApplyProperties(HitDocumentType? documentType, IReadOnlyList<HitTag> tags)
  {
    ArgumentNullException.ThrowIfNull(tags);
    DocumentTypeName = documentType?.Name;
    Tags = TagChips(tags, _accessTip);
    if (_hit is not null)
    {
      _hit = _hit with { DocumentType = documentType, Tags = tags };
      Redraw();
    }

    OnPropertyChanged(nameof(DocumentTypeId));
    OnPropertyChanged(nameof(TypeLink));
  }

  /// <summary>
  /// Shows a changed type, status, assignee or date (WORK-1) without searching again. Rows not made from a hit stay as they are.
  /// </summary>
  /// <param name="change">Returns the hit with the new values.</param>
  /// <exception cref="ArgumentNullException"><paramref name="change"/> is null.</exception>
  public void ApplyHit(Func<SearchHit, SearchHit> change)
  {
    ArgumentNullException.ThrowIfNull(change);
    if (_hit is null)
    {
      return;
    }

    _hit = change(_hit);
    DocumentTypeName = string.IsNullOrWhiteSpace(_hit.DocumentType?.Name) ? null : _hit.DocumentType.Name;
    Redraw();
    foreach (string name in WorkProperties)
    {
      OnPropertyChanged(name);
    }
  }

  /// <summary>The hit the row shows now; <c>null</c> for a row made directly.</summary>
  internal SearchHit? Hit => _hit;

  private static readonly string[] WorkProperties =
  [
    nameof(DocumentTypeId),
    nameof(TypeLink),
    nameof(Status),
    nameof(HasStatus),
    nameof(StatusLink),
    nameof(AssigneeLink),
    nameof(DueText),
    nameof(DocumentDateText),
  ];

  private void Redraw()
  {
    if (_hit is not null && _zone is not null)
    {
      DetailParts = DetailPartsOf(_hit, _zone);
      Detail = DetailPart.TextOf(DetailParts);
      AccessibleName = DescribeAccessibleName(_hit, _zone);
    }
  }

  /// <summary>The document's status (WORK-1), or <c>null</c>.</summary>
  public HitStatus? Status => _hit?.Status;

  /// <summary><c>true</c> when the document has a status: its label shows.</summary>
  public bool HasStatus => Status is not null;

  /// <summary>The status as a filter (the label); <c>null</c> for none.</summary>
  public FilterLink? StatusLink => Status is { } status ? FilterLink.ForStatus(status.Id, status.Name, status.Category) : null;

  /// <summary>The assignee as a filter (the table's cell); <c>null</c> for none.</summary>
  public FilterLink? AssigneeLink => LinkForAssignee(_hit);

  /// <summary>The table's Due cell, e.g. "12 Jan 2027"; empty for none.</summary>
  public string DueText => DayText(_hit?.DueDate);

  /// <summary>The table's Document date cell; empty for none.</summary>
  public string DocumentDateText => DayText(_hit?.DocumentDate);

  /// <summary><c>true</c> when the document has tags.</summary>
  public bool HasTags => Tags.Count > 0;

  /// <summary>The title, e.g. "Lease agreement" or "Document 10423 · Invoice.pdf".</summary>
  public string Title { get; }

  /// <summary>The facts: page, file name (unless the title has it), author and upload day.</summary>
  [ObservableProperty]
  public partial string Detail { get; private set; }

  /// <summary><see cref="Detail"/> in pieces: the document type and the author filter the search when clicked (UI-46).</summary>
  [ObservableProperty]
  public partial IReadOnlyList<DetailPart> DetailParts { get; private set; }

  /// <summary>The document type as a filter (the table's cell); <c>null</c> for none.</summary>
  public FilterLink? TypeLink => LinkForType(_hit);

  /// <summary>The author as a filter (the table's cell); <c>null</c> for none.</summary>
  public FilterLink? AuthorLink => FilterLink.ForAuthor(_hit?.FileAuthor);

  /// <summary>The matching sheet's id (opened by the viewer, and the thumbnail shown).</summary>
  public Guid SheetId { get; }

  /// <summary>The bundle's id (opened by the viewer).</summary>
  public Guid BundleId { get; }

  /// <summary>The screen reader label, e.g. "Lease agreement, PDF, document 10423, sheet 3, Invoice.pdf, Alex Morgan, uploaded 1 December 2026".</summary>
  [ObservableProperty]
  public partial string AccessibleName { get; private set; }

  /// <summary>The page text around the match, in parts; empty when the page text didn't match.</summary>
  public IReadOnlyList<SnippetPart> Snippet { get; }

  /// <summary>The source file's content type, e.g. "application/pdf"; <c>null</c> when unknown.</summary>
  public string? ContentType { get; }

  /// <summary>The bundle's document number; <c>null</c> when unknown.</summary>
  public long? DocumentNumber { get; }

  /// <summary>"No. 10423"; empty when the number is unknown.</summary>
  public string DocumentNumberText =>
    DocumentNumber is long number ? string.Format(CultureInfo.InvariantCulture, "No. {0}", number) : string.Empty;

  /// <summary>How many pages the document has (UI-30); <c>null</c> when unknown.</summary>
  public int? PageCount { get; private set; }

  /// <summary>The table's Pages cell, e.g. "12"; empty when the count is unknown.</summary>
  public string PageCountText => PageCount is int count ? count.ToString("N0", CultureInfo.InvariantCulture) : string.Empty;

  /// <summary>The file's author, trimmed; <c>null</c> when it has none.</summary>
  public string? Author { get; private set; }

  /// <summary>The table's Uploaded cell, the local day, e.g. "1 Dec 2026"; empty when unknown.</summary>
  public string UploadedText { get; private set; }

  /// <summary>
  /// The table's title (UI-30): the own title, else the file name, else "Document 10423" (see
  /// <see cref="DocumentTitle.ForTable"/>). The number has its own column, and the title sort orders by this text.
  /// </summary>
  public string TableTitle { get; private set; }

  /// <summary>The grid tile's facts, e.g. "No. 10423 · 12 sheets" or "No. 10423 · 1 sheet"; a missing part is dropped.</summary>
  public string TileFacts => DescribeTileFacts(DocumentNumber, PageCount);

  /// <summary>The type badge's text, e.g. "PDF" or "DOCX"; <c>null</c> when the type is unknown.</summary>
  public string? TypeLabel { get; }

  /// <summary><c>true</c> when <see cref="TypeLabel"/> is set.</summary>
  public bool HasTypeLabel => TypeLabel is not null;

  /// <summary><c>true</c> when <see cref="Snippet"/> has text.</summary>
  public bool HasSnippet => Snippet.Count > 0;

  /// <summary>The bundle's matching pages that came with the search, in page order; empty for a blank query.</summary>
  public IReadOnlyList<MatchingPage> MatchingPages { get; }

  /// <summary>How many of the bundle's pages match in all.</summary>
  public long MatchingPageCount { get; }

  /// <summary>"Matches on sheets 3, 7, 9 and 4 more"; empty when no page is listed.</summary>
  public string MatchingPagesText { get; }

  /// <summary>"Matches on sheet " or "Matches on sheets ", before the links.</summary>
  public string MatchingPagesPrefix { get; }

  /// <summary>The first <see cref="ShownMatchingPages"/> page numbers, each a link.</summary>
  public IReadOnlyList<MatchingPageLink> MatchingPageLinks { get; }

  /// <summary>" and 4 more" after the links, or empty.</summary>
  public string MoreMatchingPagesText { get; }

  /// <summary><c>true</c> when the row lists matching pages.</summary>
  public bool HasMatchingPages => MatchingPageLinks.Count > 0;

  /// <summary>The thumbnail's image bytes; <c>null</c> while the row is off screen, loading, or when loading failed.</summary>
  [ObservableProperty]
  public partial byte[]? Image { get; internal set; }

  /// <summary><c>true</c> when the thumbnail could not be loaded.</summary>
  [ObservableProperty]
  public partial bool HasFailed { get; internal set; }

  /// <summary>Creates the row for a search hit.</summary>
  /// <param name="hit">The hit.</param>
  /// <param name="zone">The time zone the upload day is taken in (the computer's local zone).</param>
  /// <param name="showMatchingPages">
  /// <c>false</c> leaves the matching pages out (a blank query lists every document, so every page "matches").
  /// </param>
  /// <param name="accessTip">Returns an Access tag's shield tooltip with its grants (POC-5b), or <c>null</c> for "Access tag".</param>
  public static SearchResultItem From(SearchHit hit, TimeZoneInfo zone, bool showMatchingPages = true, Func<Guid, string>? accessTip = null)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(zone);

    SearchResultItem item = new(
      DocumentTitle.ForResult(hit.Title, hit.FileTitle, hit.DocumentNumber, hit.FileName),
      DescribeDetail(hit, zone),
      hit.SheetId,
      hit.BundleId,
      DescribeAccessibleName(hit, zone),
      CollapseSnippet(hit.Snippet),
      hit.ContentType,
      hit.DocumentNumber,
      showMatchingPages ? hit.MatchingPages : null,
      showMatchingPages ? hit.MatchingPageCount : null,
      hit.DocumentType?.Name,
      TagChips(hit.Tags, accessTip));
    item._hit = hit;
    item.DetailParts = DetailPartsOf(hit, zone);
    item._zone = zone;
    item._accessTip = accessTip;
    item.PageCount = hit.PageCount;
    item.Author = string.IsNullOrWhiteSpace(hit.FileAuthor) ? null : hit.FileAuthor.Trim();
    item.UploadedText = UploadDay(hit, zone) is DateTime day ? day.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : string.Empty;
    item.TableTitle = DocumentTitle.ForTable(hit.Title, hit.FileTitle, hit.FileName, hit.DocumentNumber);
    return item;
  }

  /// <summary>Returns the grid tile's facts: "No. 10423 · 12 sheets", "No. 10423 · 1 sheet", "12 sheets" or "No. 10423"; empty when neither is known.</summary>
  public static string DescribeTileFacts(long? documentNumber, int? pageCount)
  {
    List<string> parts = [];
    if (documentNumber is long number)
    {
      parts.Add(string.Format(CultureInfo.InvariantCulture, "No. {0}", number));
    }

    if (pageCount is int count)
    {
      parts.Add(PagesText(count));
    }

    return string.Join(" · ", parts);
  }

  // "1 sheet" or "12 sheets".
  private static string PagesText(int count) =>
    string.Format(CultureInfo.InvariantCulture, count == 1 ? "{0:N0} sheet" : "{0:N0} sheets", count);

  /// <summary>Returns a hit's tags as chips, by name; empty for none. Access tags get a shield (POC-5b).</summary>
  /// <param name="tags">The hit's tags.</param>
  /// <param name="accessTip">Returns an Access tag's shield tooltip with its grants, or <c>null</c> for "Access tag".</param>
  public static IReadOnlyList<TagChipItem> TagChips(IReadOnlyList<HitTag>? tags, Func<Guid, string>? accessTip = null) =>
    tags is null
      ? []
      : tags.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
        .Select(t => new TagChipItem(t.Id, t.Name, TagPalette.Find(t.Color), t.IsAccess, t.IsAccess ? accessTip?.Invoke(t.Id) : null))
        .ToList();

  /// <summary>
  /// Returns "Matches on sheet 3", "Matches on sheets 3 and 7", "Matches on sheets 3, 7 and 9" or
  /// "Matches on sheets 3, 7, 9 and 4 more" (at most <see cref="ShownMatchingPages"/> numbers); empty
  /// when no page is listed.
  /// </summary>
  /// <param name="pageNumbers">The listed matching pages, in page order.</param>
  /// <param name="count">How many pages match in all.</param>
  public static string DescribeMatchingPages(IReadOnlyList<int> pageNumbers, long count)
  {
    ArgumentNullException.ThrowIfNull(pageNumbers);
    if (pageNumbers.Count == 0)
    {
      return string.Empty;
    }

    count = Math.Max(count, pageNumbers.Count);
    List<MatchingPageLink> links = LinksFor(Guid.Empty, pageNumbers.Select(p => new MatchingPage(Guid.Empty, p)).ToList(), count);
    StringBuilder text = new(count == 1 ? "Matches on sheet " : "Matches on sheets ");
    foreach (MatchingPageLink link in links)
    {
      text.Append(link.Text).Append(link.Separator);
    }

    long more = count - links.Count;
    if (more > 0)
    {
      text.AppendFormat(CultureInfo.InvariantCulture, " and {0:N0} more", more);
    }

    return text.ToString();
  }

  private static List<MatchingPageLink> LinksFor(Guid bundleId, IReadOnlyList<MatchingPage> pages, long count)
  {
    int shown = Math.Min(pages.Count, ShownMatchingPages);
    bool hasMore = count > shown;
    List<MatchingPageLink> links = new(shown);
    for (int i = 0; i < shown; i++)
    {
      // "3, 7 and 9" when these are all; "3, 7, 9 and 4 more" when more follow.
      string separator = i == shown - 1 ? string.Empty
        : i == shown - 2 && !hasMore ? " and "
        : ", ";
      links.Add(new MatchingPageLink(bundleId, pages[i].SheetId, pages[i].PageNumber, separator));
    }

    return links;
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
  /// Returns the facts line: "Page &lt;n&gt; · &lt;document type&gt; · &lt;file name&gt; · &lt;author&gt; · Uploaded &lt;d MMM yyyy&gt; ·
  /// Assigned to &lt;name&gt; · Due &lt;d MMM yyyy&gt;".
  /// The file name is left out when the title already shows it (no file title); a missing part is dropped.
  /// </summary>
  public static string DescribeDetail(SearchHit hit, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(zone);
    return DetailPart.TextOf(DetailPartsOf(hit, zone));
  }

  private static FilterLink? LinkForType(SearchHit? hit) => FilterLink.ForDocumentType(hit?.DocumentType?.Id, hit?.DocumentType?.Name);

  private static FilterLink? LinkForAssignee(SearchHit? hit) => hit?.AssignedTo is { } assignee ? FilterLink.ForAssignee(assignee.Id, assignee.DisplayName) : null;

  private static string DayText(DateOnly? day) => day?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? string.Empty;

  private static IReadOnlyList<DetailPart> DetailPartsOf(SearchHit hit, TimeZoneInfo zone)
  {
    List<DetailPart> parts = [];
    if (hit.PageNumber is int page)
    {
      parts.Add(new DetailPart(hit.PageCount is int pageCount
        ? string.Format(CultureInfo.InvariantCulture, "Sheet {0} of {1}", page, pageCount)
        : string.Format(CultureInfo.InvariantCulture, "Sheet {0}", page)));
    }
    else if (hit.PageCount is int count)
    {
      parts.Add(new DetailPart(PagesText(count)));
    }

    if (LinkForType(hit) is FilterLink type)
    {
      parts.Add(new DetailPart(type.Text, type));
    }

    if (DocumentTitle.HasTitle(hit.Title, hit.FileTitle) && !string.IsNullOrWhiteSpace(hit.FileName))
    {
      parts.Add(new DetailPart(hit.FileName));
    }

    if (FilterLink.ForAuthor(hit.FileAuthor) is FilterLink author)
    {
      parts.Add(new DetailPart(author.Text, author));
    }

    if (UploadDay(hit, zone) is DateTime day)
    {
      parts.Add(new DetailPart("Uploaded " + day.ToString("d MMM yyyy", CultureInfo.InvariantCulture)));
    }

    if (LinkForAssignee(hit) is FilterLink assignee)
    {
      parts.Add(new DetailPart("Assigned to " + assignee.Text, assignee));
    }

    if (hit.DueDate is DateOnly due)
    {
      parts.Add(new DetailPart("Due " + DayText(due)));
    }

    return DetailPart.Join(parts);
  }

  /// <summary>
  /// Returns the screen reader label: "&lt;title&gt;, &lt;type&gt;, document &lt;n&gt;, page &lt;n&gt; of &lt;count&gt;,
  /// &lt;file name&gt;, &lt;author&gt;, uploaded &lt;d MMMM yyyy&gt;, &lt;document type&gt;, status &lt;name&gt;, assigned to &lt;name&gt;, due &lt;d MMMM yyyy&gt;, tags &lt;a, b&gt;". The document
  /// number and file name are left out when the title already holds them; a missing part is dropped.
  /// </summary>
  public static string DescribeAccessibleName(SearchHit hit, TimeZoneInfo zone)
  {
    ArgumentNullException.ThrowIfNull(hit);
    ArgumentNullException.ThrowIfNull(zone);

    bool hasFileTitle = DocumentTitle.HasTitle(hit.Title, hit.FileTitle);
    List<string> parts = [DocumentTitle.ForResult(hit.Title, hit.FileTitle, hit.DocumentNumber, hit.FileName)];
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
      parts.Add(hit.PageCount is int pageCount
        ? string.Format(CultureInfo.InvariantCulture, "sheet {0} of {1}", page, pageCount)
        : string.Format(CultureInfo.InvariantCulture, "sheet {0}", page));
    }
    else if (hit.PageCount is int count)
    {
      parts.Add(PagesText(count));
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

    if (!string.IsNullOrWhiteSpace(hit.DocumentType?.Name))
    {
      parts.Add(hit.DocumentType.Name);
    }

    if (hit.Status is { } status)
    {
      parts.Add("status " + status.Name);
    }

    if (hit.AssignedTo is { } assignee)
    {
      parts.Add("assigned to " + assignee.DisplayName);
    }

    if (hit.DueDate is DateOnly due)
    {
      parts.Add("due " + due.ToString("d MMMM yyyy", CultureInfo.InvariantCulture));
    }

    IReadOnlyList<TagChipItem> tags = TagChips(hit.Tags);
    if (tags.Count > 0)
    {
      parts.Add((tags.Count == 1 ? "tag " : "tags ") + string.Join(" ", tags.Select(t => t.Name)));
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

  void IThumbnailTarget.SetImage(byte[]? image) => Image = image;

  void IThumbnailTarget.MarkFailed() => HasFailed = true;

  private static DateTime? UploadDay(SearchHit hit, TimeZoneInfo zone) =>
    hit.UploadedAt is DateTimeOffset uploadedAt ? TimeZoneInfo.ConvertTime(uploadedAt, zone).DateTime : null;
}