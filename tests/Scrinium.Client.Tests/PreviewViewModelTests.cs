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

  private static byte[] PdfOf(Guid sheetId) => sheetId.ToByteArray();
}