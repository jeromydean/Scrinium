using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class PreviewViewModelTests
{
  private static readonly Guid BundleId = Guid.Parse("22222222-2222-2222-2222-222222222222");
  private static readonly Guid[] SheetIds = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

  [Fact]
  public async Task ShowAsync_Result_LoadsItsPageAndPosition()
  {
    Mock<IScriniumApiClient> apiClient = ThreePages();
    using PreviewViewModel preview = new(apiClient.Object);
    SearchResultItem item = Item(SheetIds[1]);

    await preview.ShowAsync(item, [5]);

    Assert.True(preview.IsOpen);
    Assert.Equal("Lease", preview.Title);
    Assert.Equal(PdfOf(SheetIds[1]), preview.Pdf);
    Assert.Equal([5], preview.Placeholder);
    Assert.Equal("Page 2 of 3", preview.PageLabel);
    Assert.Equal("No. 10423 · PDF · Page 2 of 3", preview.Facts);
    Assert.Equal(SheetIds[1], preview.CurrentSheetId);
    Assert.True(preview.CanGoPrevious);
    Assert.True(preview.CanGoNext);
    Assert.False(preview.IsLoading);
  }

  [Fact]
  public async Task NextCommand_AfterShow_ShowsTheNextPage()
  {
    Mock<IScriniumApiClient> apiClient = ThreePages();
    using PreviewViewModel preview = new(apiClient.Object);
    await preview.ShowAsync(Item(SheetIds[1]));

    await preview.NextCommand.ExecuteAsync(null);

    Assert.Equal(PdfOf(SheetIds[2]), preview.Pdf);
    Assert.Equal("Page 3 of 3", preview.PageLabel);
    Assert.Equal(SheetIds[2], preview.CurrentSheetId);
    Assert.False(preview.CanGoNext);
    Assert.False(preview.NextCommand.CanExecute(null));
  }

  [Fact]
  public async Task PreviousCommand_OnTheFirstPage_CannotExecute()
  {
    Mock<IScriniumApiClient> apiClient = ThreePages();
    using PreviewViewModel preview = new(apiClient.Object);

    await preview.ShowAsync(Item(SheetIds[0]));

    Assert.False(preview.PreviousCommand.CanExecute(null));
    Assert.True(preview.NextCommand.CanExecute(null));
  }

  [Fact]
  public async Task ShowAsync_PageFails_SetsTheError()
  {
    Mock<IScriniumApiClient> apiClient = ThreePages();
    apiClient.Setup(c => c.GetPagePdfAsync(SheetIds[0], It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The page could not be loaded."));
    using PreviewViewModel preview = new(apiClient.Object);

    await preview.ShowAsync(Item(SheetIds[0]));

    Assert.Equal("The page could not be loaded.", preview.Error);
    Assert.True(preview.HasError);
    Assert.Null(preview.Pdf);
    Assert.False(preview.IsLoading);
  }

  [Fact]
  public async Task ShowAsync_SheetListFails_ShowsThePageWithoutFlipping()
  {
    Mock<IScriniumApiClient> apiClient = ThreePages();
    apiClient.Setup(c => c.GetBundleSheetsAsync(BundleId, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("Not available."));
    using PreviewViewModel preview = new(apiClient.Object);

    await preview.ShowAsync(Item(SheetIds[1]));

    Assert.Equal(PdfOf(SheetIds[1]), preview.Pdf);
    Assert.Equal("Not available.", preview.Error);
    Assert.Equal(string.Empty, preview.PageLabel);
    Assert.False(preview.CanGoNext);
    Assert.Equal("No. 10423 · PDF", preview.Facts);
  }

  [Fact]
  public async Task ShowAsync_AnotherResultWhileTheFirstLoads_DropsTheFirstAnswer()
  {
    Mock<IScriniumApiClient> apiClient = ThreePages();
    TaskCompletionSource<byte[]> slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
    apiClient.Setup(c => c.GetPagePdfAsync(SheetIds[0], It.IsAny<CancellationToken>())).Returns(slow.Task);
    using PreviewViewModel preview = new(apiClient.Object);
    Task first = preview.ShowAsync(Item(SheetIds[0]));

    await preview.ShowAsync(Item(SheetIds[2]));
    slow.SetResult([1]);
    await first;

    Assert.Equal(PdfOf(SheetIds[2]), preview.Pdf);
    Assert.Equal("Page 3 of 3", preview.PageLabel);
  }

  [Fact]
  public async Task Close_AfterShow_EmptiesThePane()
  {
    Mock<IScriniumApiClient> apiClient = ThreePages();
    using PreviewViewModel preview = new(apiClient.Object);
    await preview.ShowAsync(Item(SheetIds[1]));

    preview.Close();

    Assert.False(preview.IsOpen);
    Assert.Null(preview.Pdf);
    Assert.Equal(string.Empty, preview.Title);
    Assert.Equal(string.Empty, preview.PageLabel);
    Assert.Null(preview.CurrentSheetId);
  }

  [Theory]
  [InlineData(-1, 0, "No. 10423 · PDF")]
  [InlineData(0, 12, "No. 10423 · PDF · Page 1 of 12")]
  public void DescribeFacts_Position_ReturnsTheLine(int index, int count, string expected)
  {
    Assert.Equal(expected, PreviewViewModel.DescribeFacts(Item(SheetIds[0]), index, count));
  }

  [Fact]
  public void DescribeFacts_NoNumberOrType_ReturnsOnlyThePage()
  {
    SearchResultItem item = new("Document ?", string.Empty, SheetIds[0], BundleId);

    Assert.Equal("Page 2 of 3", PreviewViewModel.DescribeFacts(item, 1, 3));
  }

  [Fact]
  public async Task ShowAsync_ResultWithMatchingPages_ListsThemInTheHitsTab()
  {
    PreviewViewModel preview = new(ThreePages().Object);

    await preview.ShowAsync(ItemWithHits(SheetIds[0], count: 5, 1, 3));

    Assert.True(preview.HasHits);
    Assert.Equal(["Page 1", "Page 3"], preview.Hits.Select(h => h.Label));
    Assert.Equal([SheetIds[0], SheetIds[2]], preview.Hits.Select(h => h.SheetId));
    Assert.True(preview.Hits[0].IsCurrent);
    Assert.Equal("and 3 more pages match", preview.HitsNote);
    Assert.False(preview.IsHitsTabSelected);
  }

  [Fact]
  public async Task ShowHitCommand_Hit_ShowsThatPageAndGoesBackToThePreviewTab()
  {
    PreviewViewModel preview = new(ThreePages().Object);
    await preview.ShowAsync(ItemWithHits(SheetIds[0], count: 2, 1, 3));
    preview.SelectHitsTabCommand.Execute(null);
    Assert.True(preview.IsHitsTabSelected);

    await preview.ShowHitCommand.ExecuteAsync(preview.Hits[1]);

    Assert.False(preview.IsHitsTabSelected);
    Assert.Equal(SheetIds[2], preview.CurrentSheetId);
    Assert.Equal(PdfOf(SheetIds[2]), preview.Pdf);
    Assert.Equal("Page 3 of 3", preview.PageLabel);
    Assert.True(preview.Hits[1].IsCurrent);
    Assert.False(preview.Hits[0].IsCurrent);
  }

  [Fact]
  public async Task ShowHitCommand_HitOfAnotherResult_DoesNothing()
  {
    PreviewViewModel preview = new(ThreePages().Object);
    await preview.ShowAsync(ItemWithHits(SheetIds[0], count: 1, 1));

    await preview.ShowHitCommand.ExecuteAsync(new ThumbnailItem(SheetIds[2], 2));

    Assert.Equal(SheetIds[0], preview.CurrentSheetId);
  }

  [Fact]
  public async Task Close_AfterHits_EmptiesTheHitsTab()
  {
    PreviewViewModel preview = new(ThreePages().Object);
    await preview.ShowAsync(ItemWithHits(SheetIds[0], count: 1, 1));
    preview.SelectHitsTabCommand.Execute(null);

    preview.Close();

    Assert.Empty(preview.Hits);
    Assert.False(preview.HasHits);
    Assert.False(preview.IsHitsTabSelected);
    Assert.Equal(string.Empty, preview.HitsNote);
  }

  [Fact]
  public async Task ShowAsync_ResultWithoutMatchingPages_HasNoHits()
  {
    PreviewViewModel preview = new(ThreePages().Object);

    await preview.ShowAsync(Item(SheetIds[0]));

    Assert.False(preview.HasHits);
    Assert.Equal(string.Empty, preview.HitsNote);
  }

  [Fact]
  public async Task SelectDetailsTabCommand_Result_LoadsTheBundlesFactsOnceAndHidesThePage()
  {
    Mock<IScriniumApiClient> apiClient = ThreePages();
    apiClient.Setup(c => c.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleDetails(
      BundleId, 10423, null, "Document 10423 · Lease.pdf", DateTimeOffset.UnixEpoch, "someone_else", 3,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 10, 3)], new PageTextCounts(3, 0, 0), new AccessSummary(1, 0, 0, 0)));
    apiClient.Setup(c => c.GetBundleMetadataAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleMetadata(BundleId, []));
    PreviewViewModel preview = new(apiClient.Object);
    await preview.ShowAsync(Item(SheetIds[0]));
    Assert.True(preview.IsPreviewTabSelected);

    await preview.SelectDetailsTabCommand.ExecuteAsync(null);
    preview.SelectPreviewTabCommand.Execute(null);
    await preview.SelectDetailsTabCommand.ExecuteAsync(null);

    Assert.True(preview.IsDetailsTabSelected);
    Assert.False(preview.IsPreviewTabSelected);
    Assert.False(preview.IsHitsTabSelected);
    Assert.NotNull(preview.Details);
    Assert.Equal("Document 10423 · Lease.pdf", preview.Details.Title);
    apiClient.Verify(c => c.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SelectHitsTabCommand_OnDetails_LeavesDetails()
  {
    PreviewViewModel preview = new(ThreePages().Object);
    await preview.ShowAsync(ItemWithHits(SheetIds[0], count: 1, 1));
    await preview.SelectDetailsTabCommand.ExecuteAsync(null);

    preview.SelectHitsTabCommand.Execute(null);

    Assert.True(preview.IsHitsTabSelected);
    Assert.False(preview.IsDetailsTabSelected);
  }

  [Fact]
  public async Task ShowAsync_NextResult_GoesBackToThePreviewTabWithFreshDetails()
  {
    PreviewViewModel preview = new(ThreePages().Object);
    await preview.ShowAsync(Item(SheetIds[0]));
    await preview.SelectDetailsTabCommand.ExecuteAsync(null);
    InspectorViewModel? first = preview.Details;

    await preview.ShowAsync(Item(SheetIds[1]));

    Assert.True(preview.IsPreviewTabSelected);
    Assert.NotSame(first, preview.Details);
  }

  [Fact]
  public void Constructor_NullApiClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new PreviewViewModel(null!)); // null! tests the guard.
  }

  private static Mock<IScriniumApiClient> ThreePages()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(BundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(BundleId, 10423, SheetIds.Select((id, i) => new BundleSheet(id, i + 1)).ToList()));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
    return apiClient;
  }

  private static SearchResultItem Item(Guid sheetId) =>
    new("Lease", "Page 1", sheetId, BundleId, contentType: "application/pdf", documentNumber: 10423);

  private static SearchResultItem ItemWithHits(Guid sheetId, long count, params int[] pages) =>
    new(
      "Lease",
      "Page 1",
      sheetId,
      BundleId,
      documentNumber: 10423,
      matchingPages: pages.Select(p => new MatchingPage(SheetIds[p - 1], p)).ToList(),
      matchingPageCount: count);

  private static byte[] PdfOf(Guid sheetId) => sheetId.ToByteArray();
}