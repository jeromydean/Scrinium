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
  public void From_HitWithFileName_DetailIsPageAndFileName()
  {
    SearchResultItem item = SearchResultItem.From(new SearchHit(SheetId, BundleId, 3, 10423, "Invoice_2024-03.pdf"), TimeZoneInfo.Utc);

    Assert.Equal("Document 10423", item.Title);
    Assert.Equal("Page 3 · Invoice_2024-03.pdf", item.Detail);
    Assert.Equal(SheetId, item.SheetId);
    Assert.Equal(BundleId, item.BundleId);
    Assert.Equal("Document 10423, page 3, Invoice_2024-03.pdf", item.AccessibleName);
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

    Assert.Equal(("Document ?", "Page 1"), (item.Title, item.Detail));
  }

  [Theory]
  [InlineData("Invoice.pdf", true, "Page 3 · Invoice.pdf · Uploaded 1 Dec 2026")]
  [InlineData(null, true, "Page 3 · Uploaded 1 Dec 2026")]
  [InlineData("Invoice.pdf", false, "Page 3 · Invoice.pdf")]
  [InlineData(null, false, "Page 3")]
  public void DescribeDetail_Facts_LeavesOutMissingParts(string? fileName, bool hasUploadTime, string expected)
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, fileName, UploadedAt: hasUploadTime ? Noon : null);

    Assert.Equal(expected, SearchResultItem.DescribeDetail(hit, TimeZoneInfo.Utc));
  }

  [Fact]
  public void From_HitWithoutPageNumber_LeavesThePageOut()
  {
    SearchHit hit = new(SheetId, BundleId, null, 10423, "Invoice.pdf");

    SearchResultItem item = SearchResultItem.From(hit, TimeZoneInfo.Utc);

    Assert.Equal("Invoice.pdf", item.Detail);
    Assert.Equal("Document 10423, Invoice.pdf", item.AccessibleName);
  }

  [Fact]
  public void DescribeDetail_UploadNearMidnight_UsesTheDayInTheGivenZone()
  {
    SearchHit hit = new(SheetId, BundleId, 1, 1, UploadedAt: new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero));

    Assert.Equal("Page 1 · Uploaded 2 Dec 2026", SearchResultItem.DescribeDetail(hit, PlusTwo));
    Assert.Equal("Page 1 · Uploaded 1 Dec 2026", SearchResultItem.DescribeDetail(hit, TimeZoneInfo.Utc));
  }

  [Theory]
  [InlineData("Invoice.pdf", true, "Document 10423, page 3, Invoice.pdf, uploaded 1 December 2026")]
  [InlineData(null, true, "Document 10423, page 3, uploaded 1 December 2026")]
  [InlineData(null, false, "Document 10423, page 3")]
  public void DescribeAccessibleName_Facts_LeavesOutMissingParts(string? fileName, bool hasUploadTime, string expected)
  {
    SearchHit hit = new(SheetId, BundleId, 3, 10423, fileName, UploadedAt: hasUploadTime ? Noon : null);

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
    SearchResultItem item = new("Document 7", "Page 1", SheetId, BundleId);

    Assert.Equal("Document 7, Page 1", item.AccessibleName);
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
    SearchResultItem item = new("Document 1", "Page 1", SheetId, BundleId);

    Assert.Null(item.ContentType);
  }
}