using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class SearchResultItemTests
{
  private static readonly Guid SheetId = Guid.NewGuid();
  private static readonly Guid BundleId = Guid.NewGuid();
  private static readonly DateTimeOffset Noon = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
  private static readonly TimeZoneInfo PlusTwo = TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2");

  [Fact]
  public void From_HitWithTypeAndTags_TypeInFactsAndNameAndTagChipsByName()
  {
    Guid finance = Guid.NewGuid();
    Guid audit = Guid.NewGuid();
    SearchHit hit = new(
      SheetId, BundleId, 2, 10423, "Lease.pdf", Title: "Office lease",
      DocumentType: new HitDocumentType(Guid.NewGuid(), "Contract"),
      Tags: [new HitTag(finance, "finance", "teal"), new HitTag(audit, "Audit", "nonsense")]);

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc);

    Assert.Equal("Office lease", item.Title);
    Assert.Equal("Contract", item.DocumentTypeName);
    Assert.Equal("Sheet 2 · Contract · Lease.pdf", item.Detail);
    Assert.Equal([("Audit", "slate"), ("finance", "teal")], item.Tags.Select(t => (t.Name, t.Swatch.Name)));
    Assert.Equal([audit, finance], item.Tags.Select(t => t.Id));
    Assert.True(item.HasTags);
    Assert.Equal("Filter by tag Audit", item.Tags[0].FilterName);
    Assert.EndsWith(", Contract, tags Audit finance", item.AccessibleName, StringComparison.Ordinal);
  }

  [Fact]
  public void From_HitWithoutTypeOrTags_NoChipsAndNoTypeInFacts()
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, BundleId, 1, 5, "a.pdf"), TimeZoneInfo.Utc);

    Assert.Null(item.DocumentTypeName);
    Assert.Empty(item.Tags);
    Assert.False(item.HasTags);
  }

  [Fact]
  public void From_HitWithOneTag_AccessibleNameSaysTag()
  {
    SearchHit hit = new(SheetId, BundleId, 1, 5, Tags: [new HitTag(Guid.NewGuid(), "Finance", "teal")]);

    Assert.EndsWith(", tag Finance", SearchResultItem.From(hit, TimeZoneInfo.Utc).AccessibleName, StringComparison.Ordinal);
  }

  [Fact]
  public void From_HitWithFileNameAndNoFileTitle_TitleHoldsTheFileNameAndDetailLeavesItOut()
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, BundleId, 3, 10423, "Invoice_2024-03.pdf"), TimeZoneInfo.Utc);

    Assert.Equal("Document 10423 · Invoice_2024-03.pdf", item.Title);
    Assert.Equal("Sheet 3", item.Detail);
    Assert.Equal(SheetId, item.SheetId);
    Assert.Equal(BundleId, item.BundleId);
    Assert.Equal("Document 10423 · Invoice_2024-03.pdf, sheet 3", item.AccessibleName);
    Assert.Equal("No. 10423", item.DocumentNumberText);
    Assert.Empty(item.Snippet);
    Assert.False(item.HasSnippet);
    Assert.Null(item.Image);
    Assert.False(item.HasFailed);
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData(" ")]
  public void From_HitWithoutFileName_DetailIsThePageOnly(string? fileName)
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, BundleId, 1, null, fileName), TimeZoneInfo.Utc);

    Assert.Equal(("Document ?", "Sheet 1"), (item.Title, item.Detail));
  }

  [Theory]
  [InlineData("Lease", "Invoice.pdf", "Alex Morgan", true, "Sheet 3 · Invoice.pdf · Alex Morgan · Uploaded 1 Dec 2026")]
  [InlineData(null, "Invoice.pdf", "Alex Morgan", true, "Sheet 3 · Alex Morgan · Uploaded 1 Dec 2026")]
  [InlineData("Lease", null, null, true, "Sheet 3 · Uploaded 1 Dec 2026")]
  [InlineData("Lease", "Invoice.pdf", " ", false, "Sheet 3 · Invoice.pdf")]
  [InlineData(null, null, null, false, "Sheet 3")]
  public void DescribeDetail_Facts_LeavesOutMissingParts(string? fileTitle, string? fileName, string? author, bool hasUploadTime, string expected)
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, fileName, UploadedAt: hasUploadTime ? Noon : null, FileTitle: fileTitle, FileAuthor: author);

    Assert.Equal(expected, SearchResultItem.DescribeDetail(hit, TimeZoneInfo.Utc));
  }

  [Fact]
  public void From_HitWithoutPageNumber_LeavesThePageOut()
  {
    SearchHit hit = new(SheetId, BundleId, null, 10423, "Invoice.pdf");

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc);

    Assert.Equal(string.Empty, item.Detail);
    Assert.Equal("Document 10423 · Invoice.pdf", item.AccessibleName);
  }

  [Fact]
  public void DescribeDetail_UploadNearMidnight_UsesTheDayInTheGivenZone()
  {
    SearchHit hit = new(SheetId, BundleId, 1, 1, UploadedAt: new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero));

    Assert.Equal("Sheet 1 · Uploaded 2 Dec 2026", SearchResultItem.DescribeDetail(hit, PlusTwo));
    Assert.Equal("Sheet 1 · Uploaded 1 Dec 2026", SearchResultItem.DescribeDetail(hit, TimeZoneInfo.Utc));
  }

  [Theory]
  [InlineData(null, "Invoice.pdf", true, "Document 10423 · Invoice.pdf, sheet 3, uploaded 1 December 2026")]
  [InlineData(null, null, true, "Document 10423, sheet 3, uploaded 1 December 2026")]
  [InlineData(null, null, false, "Document 10423, sheet 3")]
  [InlineData("Lease agreement", "Lease.pdf", true, "Lease agreement, document 10423, sheet 3, Lease.pdf, uploaded 1 December 2026")]
  public void DescribeAccessibleName_Facts_LeavesOutMissingParts(string? fileTitle, string? fileName, bool hasUploadTime, string expected)
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, fileName, UploadedAt: hasUploadTime ? Noon : null, FileTitle: fileTitle);

    Assert.Equal(expected, SearchResultItem.DescribeAccessibleName(hit, TimeZoneInfo.Utc));
    Assert.Equal(expected, SearchResultItem.From(hit, TimeZoneInfo.Utc).AccessibleName);
  }

  [Fact]
  public void From_HitWithSnippet_KeepsThePartsCollapsedAndHasSnippet()
  {
    SearchHit hit = new(SheetId, BundleId, 1, 1, Snippet: [new SnippetPart("Total\n  due ", false), new SnippetPart("tax", true)]);

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc);

    Assert.True(item.HasSnippet);
    Assert.Equal([new SnippetPart("Total due ", false), new SnippetPart("tax", true)], item.Snippet);
  }

  [Fact]
  public void CollapseSnippet_Null_ReturnsEmpty()
  {
    Assert.Empty(SearchResultItem.CollapseSnippet(null));
  }

  [Fact]
  public void CollapseSnippet_Empty_ReturnsEmpty()
  {
    Assert.Empty(SearchResultItem.CollapseSnippet([]));
  }

  [Fact]
  public void CollapseSnippet_WhitespaceAcrossParts_CollapsesToOneSpaceAndTrimsTheEnds()
  {
    IReadOnlyList<SnippetPart> parts =
    [
      new SnippetPart("  \r\nThe ", false),
      new SnippetPart("invoice", true),
      new SnippetPart(" \n\t ", false),
      new SnippetPart("  total\t\tsum", true),
      new SnippetPart(" \n", false),
    ];

    IReadOnlyList<SnippetPart> collapsed = SearchResultItem.CollapseSnippet(parts);

    Assert.Equal(
      [new SnippetPart("The ", false), new SnippetPart("invoice", true), new SnippetPart(" ", false), new SnippetPart("total sum", true)],
      collapsed);
  }

  [Fact]
  public void CollapseSnippet_OnlyWhitespace_ReturnsEmpty()
  {
    Assert.Empty(SearchResultItem.CollapseSnippet([new SnippetPart(" \n ", false), new SnippetPart("\t", true)]));
  }

  [Fact]
  public void Constructor_NoAccessibleName_UsesTitleAndDetail()
  {
    SearchResultItem item = new("Document 7", "Sheet 1", SheetId, BundleId);

    Assert.Equal("Document 7, Sheet 1", item.AccessibleName);
    Assert.False(item.HasSnippet);
  }

  [Fact]
  public void From_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SearchResultItem.From(null!, TimeZoneInfo.Utc)); // null! tests the guard.
  }

  [Fact]
  public void From_NullZone_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => SearchResultItem.From(new SearchHit(SheetId, BundleId, 1, 1), null!)); // null! tests the guard.
  }

  [Theory]
  [InlineData("application/pdf")]
  [InlineData(null)]
  public void From_Hit_KeepsTheContentType(string? contentType)
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, BundleId, 1, 1, "a.pdf", contentType), TimeZoneInfo.Utc);

    Assert.Equal(contentType, item.ContentType);
  }

  [Fact]
  public void Constructor_NoContentType_IsNull()
  {
    SearchResultItem item = new("Document 1", "Sheet 1", SheetId, BundleId);

    Assert.Null(item.ContentType);
  }

  [Fact]
  public void From_HitWithFileTitleAuthorAndType_ShowsThemAll()
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, "Lease.pdf", "application/pdf", Noon, FileTitle: " Lease agreement ", FileAuthor: "Alex Morgan");

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc);

    Assert.Equal("Lease agreement", item.Title);
    Assert.Equal("Sheet 3 · Lease.pdf · Alex Morgan · Uploaded 1 Dec 2026", item.Detail);
    Assert.Equal("PDF", item.TypeLabel);
    Assert.True(item.HasTypeLabel);
    Assert.Equal(10423, item.DocumentNumber);
    Assert.Equal("Lease agreement, PDF, document 10423, sheet 3, Lease.pdf, Alex Morgan, uploaded 1 December 2026", item.AccessibleName);
  }

  [Theory]
  [InlineData("application/pdf", "PDF")]
  [InlineData("APPLICATION/PDF", "PDF")]
  [InlineData("text/plain; charset=utf-8", "TXT")]
  [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "DOCX")]
  [InlineData("image/tiff", "TIFF")]
  [InlineData("application/x-unknown", null)]
  [InlineData(" ", null)]
  [InlineData(null, null)]
  public void FileTypeLabel_ContentType_ReturnsTheBadgeText(string? contentType, string? expected)
  {
    Assert.Equal(expected, SearchResultItem.FileTypeLabel(contentType));
  }

  [Fact]
  public void DocumentNumberText_NoNumber_IsEmpty()
  {
    SearchResultItem item = new("Document ?", "Sheet 1", SheetId, BundleId);

    Assert.Equal(string.Empty, item.DocumentNumberText);
    Assert.False(item.HasTypeLabel);
  }

  [Theory]
  [InlineData(new int[0], 0L, "")]
  [InlineData(new[] { 3 }, 1L, "Matches on sheet 3")]
  [InlineData(new[] { 3, 7 }, 2L, "Matches on sheets 3 and 7")]
  [InlineData(new[] { 3, 7, 9 }, 3L, "Matches on sheets 3, 7 and 9")]
  [InlineData(new[] { 3, 7, 9, 10, 11, 12, 15 }, 10L, "Matches on sheets 3, 7, 9 and 7 more")]
  [InlineData(new[] { 3 }, 5L, "Matches on sheets 3 and 4 more")]
  [InlineData(new[] { 3, 7, 9 }, 1L, "Matches on sheets 3, 7 and 9")]
  [InlineData(new[] { 3, 7, 9 }, 12_345L, "Matches on sheets 3, 7, 9 and 12,342 more")]
  public void DescribeMatchingPages_PagesAndCount_ReturnsTheRowText(int[] pages, long count, string expected)
  {
    Assert.Equal(expected, SearchResultItem.DescribeMatchingPages(pages, count));
  }

  [Fact]
  public void From_HitWithSevenOfTenMatchingPages_LinksTheFirstThreeAndSaysHowManyMore()
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, MatchingPages: PagesOf(3, 7, 9, 10, 11, 12, 15), MatchingPageCount: 10);

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc);

    Assert.True(item.HasMatchingPages);
    Assert.Equal("Matches on sheets ", item.MatchingPagesPrefix);
    Assert.Collection(
      item.MatchingPageLinks,
      l => Assert.Equal(("3", ", ", BundleId), (l.Text, l.Separator, l.BundleId)),
      l => Assert.Equal(("7", ", "), (l.Text, l.Separator)),
      l => Assert.Equal(("9", ""), (l.Text, l.Separator)));
    Assert.Equal(" and 7 more", item.MoreMatchingPagesText);
    Assert.Equal("Matches on sheets 3, 7, 9 and 7 more", item.MatchingPagesText);
    Assert.Equal(7, item.MatchingPages.Count);
    Assert.Equal(10, item.MatchingPageCount);
    Assert.Equal("Open sheet 3", item.MatchingPageLinks[0].AccessibleName);
  }

  [Fact]
  public void From_HitWithThreeMatchingPages_JoinsTheLastWithAnd()
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, MatchingPages: PagesOf(3, 7, 9), MatchingPageCount: 3);

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc);

    Assert.Equal([", ", " and ", ""], item.MatchingPageLinks.Select(l => l.Separator));
    Assert.Equal(string.Empty, item.MoreMatchingPagesText);
  }

  [Fact]
  public void From_HitWithoutMatchingPages_ShowsNone()
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, BundleId, 1, 10423), TimeZoneInfo.Utc);

    Assert.False(item.HasMatchingPages);
    Assert.Empty(item.MatchingPageLinks);
    Assert.Equal(string.Empty, item.MatchingPagesText);
    Assert.Equal(0, item.MatchingPageCount);
  }

  [Fact]
  public void From_MatchingPagesLeftOut_ShowsNone()
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, MatchingPages: PagesOf(1, 2), MatchingPageCount: 2);

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc, showMatchingPages: false);

    Assert.False(item.HasMatchingPages);
    Assert.Empty(item.MatchingPages);
  }

  [Theory]
  [InlineData("Signed lease", "File title", "scan.pdf", 10423L, "Signed lease")]
  [InlineData(null, " File title ", "scan.pdf", 10423L, "File title")]
  [InlineData(null, null, "scan.pdf", 10423L, "scan.pdf")]
  [InlineData(" ", null, null, 10423L, "Document 10423")]
  public void From_Hit_TableTitleIsTheOwnTitleElseTheFileNameElseTheNumber(string? title, string? fileTitle, string? fileName, long number, string expected)
  {
    SearchHit hit = new(SheetId, BundleId, 1, number, fileName, FileTitle: fileTitle, Title: title);

    Assert.Equal(expected, SearchResultItem.From(hit, TimeZoneInfo.Utc).TableTitle);
  }

  [Fact]
  public void From_Hit_FillsTheTableCells()
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, "a.pdf", "application/pdf", Noon, FileAuthor: "  Alex Morgan ", PageCount: 1234);

    SearchResultItem item = SearchResultItem.From(hit, PlusTwo);

    Assert.Equal(1234, item.PageCount);
    Assert.Equal("1,234", item.PageCountText);
    Assert.Equal("Alex Morgan", item.Author);
    Assert.Equal("1 Dec 2026", item.UploadedText);
  }

  [Fact]
  public void From_HitWithoutOptionalFacts_LeavesTheTableCellsEmpty()
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, BundleId, null, null, FileAuthor: " "), TimeZoneInfo.Utc);

    Assert.Null(item.PageCount);
    Assert.Equal(string.Empty, item.PageCountText);
    Assert.Null(item.Author);
    Assert.Equal(string.Empty, item.UploadedText);
    Assert.Equal(string.Empty, item.TileFacts);
  }

  [Theory]
  [InlineData(10423L, 1, "No. 10423 · 1 sheet")]
  [InlineData(10423L, 12, "No. 10423 · 12 sheets")]
  [InlineData(null, 12, "12 sheets")]
  [InlineData(10423L, null, "No. 10423")]
  [InlineData(null, null, "")]
  public void DescribeTileFacts_NumberAndPages_DropsAMissingPart(long? number, int? pages, string expected)
  {
    Assert.Equal(expected, SearchResultItem.DescribeTileFacts(number, pages));
  }

  [Fact]
  public void From_HitWithPageCount_TileFactsShowTheNumberAndPages()
  {
    Assert.Equal("No. 10423 · 12 sheets", SearchResultItem.From(new SearchHit(SheetId, BundleId, 3, 10423, PageCount: 12), TimeZoneInfo.Utc).TileFacts);
  }

  [Theory]
  [InlineData(3, 12, "Sheet 3 of 12")]
  [InlineData(3, null, "Sheet 3")]
  [InlineData(null, 12, "12 sheets")]
  [InlineData(null, 1, "1 sheet")]
  public void DescribeDetail_PageAndCount_SaysPageOfCount(int? page, int? count, string expected)
  {
    Assert.Equal(expected, SearchResultItem.DescribeDetail(new SearchHit(SheetId, BundleId, page, 1, PageCount: count), TimeZoneInfo.Utc));
  }

  [Fact]
  public void DescribeAccessibleName_PageAndCount_SaysPageOfCount()
  {
    string name = SearchResultItem.DescribeAccessibleName(new SearchHit(SheetId, BundleId, 3, 10423, "a.pdf", FileTitle: "Lease", PageCount: 12), TimeZoneInfo.Utc);

    Assert.Equal("Lease, document 10423, sheet 3 of 12, a.pdf", name);
  }

  private static List<MatchingPage> PagesOf(params int[] pages) => pages.Select(p => new MatchingPage(Guid.NewGuid(), p)).ToList();
}