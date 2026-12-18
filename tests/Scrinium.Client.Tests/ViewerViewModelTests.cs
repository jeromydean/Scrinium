using System.Net;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class ViewerViewModelTests : IDisposable
{
  private readonly Mock<IScriniumApiClient> _apiClient = new();
  private readonly Guid _bundleId = Guid.NewGuid();
  private readonly ViewerViewModel _viewer;

  public ViewerViewModelTests()
  {
    _viewer = new ViewerViewModel(_apiClient.Object);
  }

  public void Dispose() => _viewer.Dispose();

  [Fact]
  public async Task OpenAsync_SheetInBundle_ShowsThatPageWithTitleAndLabel()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 5);

    await _viewer.OpenAsync(_bundleId, sheets[2]);

    Assert.True(_viewer.IsOpen);
    Assert.Equal("Invoice.pdf", _viewer.Title);
    Assert.Equal("Page 3 of 5", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[2]), _viewer.CurrentPdf);
    Assert.Equal(2, _viewer.CurrentIndex);
    Assert.False(_viewer.IsLoading);
    Assert.Null(_viewer.PageError);
  }

  [Fact]
  public async Task OpenAsync_SheetNotInBundle_StartsAtTheRoot()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 3);

    await _viewer.OpenAsync(_bundleId, Guid.NewGuid());

    Assert.Equal("Page 1 of 3", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[0]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task OpenAsync_WhileLoading_IsLoadingWithoutPage()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 1);
    TaskCompletionSource<byte[]> page = new();
    _apiClient.Setup(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>())).Returns(page.Task);

    Task opening = _viewer.OpenAsync(_bundleId, sheets[0]);

    Assert.True(_viewer.IsLoading);
    Assert.Null(_viewer.CurrentPdf);
    Assert.Equal("Page 1 of 1", _viewer.PageLabel);
    page.SetResult([42]);
    await opening;
    Assert.False(_viewer.IsLoading);
    Assert.Equal([42], _viewer.CurrentPdf);
  }

  [Fact]
  public async Task NavigationCommands_FlipThroughTheBundleAndStopAtBothEnds()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 4);
    await _viewer.OpenAsync(_bundleId, sheets[0]);
    Assert.False(_viewer.CanGoPrevious);
    Assert.False(_viewer.PreviousCommand.CanExecute(null));
    Assert.False(_viewer.FirstCommand.CanExecute(null));
    Assert.True(_viewer.CanGoNext);

    await _viewer.NextCommand.ExecuteAsync(null);
    Assert.Equal("Page 2 of 4", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[1]), _viewer.CurrentPdf);

    await _viewer.LastCommand.ExecuteAsync(null);
    Assert.Equal("Page 4 of 4", _viewer.PageLabel);
    Assert.False(_viewer.CanGoNext);
    Assert.False(_viewer.NextCommand.CanExecute(null));
    Assert.False(_viewer.LastCommand.CanExecute(null));
    Assert.True(_viewer.CanGoPrevious);

    await _viewer.PreviousCommand.ExecuteAsync(null);
    Assert.Equal("Page 3 of 4", _viewer.PageLabel);

    await _viewer.FirstCommand.ExecuteAsync(null);
    Assert.Equal("Page 1 of 4", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[0]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task OpenAsync_OnePageBundle_CannotFlip()
  {
    List<Guid> sheets = SetupBundle("Letter.pdf", 1);

    await _viewer.OpenAsync(_bundleId, sheets[0]);

    Assert.Equal("Page 1 of 1", _viewer.PageLabel);
    Assert.False(_viewer.CanGoPrevious);
    Assert.False(_viewer.CanGoNext);
    Assert.False(_viewer.NextCommand.CanExecute(null));
    Assert.False(_viewer.PreviousCommand.CanExecute(null));
  }

  [Fact]
  public async Task OpenAsync_InTheMiddle_PrefetchesTheNextThreeAndThePreviousOneOnly()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 8);
    List<Guid> fetched = RecordFetches();

    await _viewer.OpenAsync(_bundleId, sheets[2]);

    Assert.Equal([sheets[2], sheets[3], sheets[4], sheets[5], sheets[1]], fetched);
  }

  [Fact]
  public async Task NextCommand_PageAlreadyPrefetched_IsNotFetchedAgain()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 3);
    await _viewer.OpenAsync(_bundleId, sheets[0]);

    await _viewer.NextCommand.ExecuteAsync(null);
    await _viewer.PreviousCommand.ExecuteAsync(null);
    await _viewer.NextCommand.ExecuteAsync(null);

    foreach (Guid sheet in sheets)
    {
      _apiClient.Verify(c => c.GetPagePdfAsync(sheet, It.IsAny<CancellationToken>()), Times.Once);
    }

    Assert.Equal(PdfOf(sheets[1]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task Cache_ElevenPagesKept_DropsTheLeastRecentlyUsedAndFetchesItAgain()
  {
    List<Guid> sheets = SetupBundle("Big.pdf", 15);
    await _viewer.OpenAsync(_bundleId, sheets[0]);

    // Pages 0..14 are shown or prefetched in turn; at most 10 are kept, so page 0 is dropped.
    for (int i = 1; i < 15; i++)
    {
      await _viewer.NextCommand.ExecuteAsync(null);
    }

    await _viewer.FirstCommand.ExecuteAsync(null);

    _apiClient.Verify(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>()), Times.Exactly(2));
    _apiClient.Verify(c => c.GetPagePdfAsync(sheets[14], It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(PdfOf(sheets[0]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task OpenAsync_PageFails_ShowsTheErrorAndStillFlips()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 3);
    _apiClient.Setup(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("This page isn't available.", HttpStatusCode.NotFound));

    await _viewer.OpenAsync(_bundleId, sheets[0]);

    Assert.Equal("This page isn't available.", _viewer.PageError);
    Assert.True(_viewer.HasPageError);
    Assert.Null(_viewer.CurrentPdf);
    Assert.False(_viewer.IsLoading);
    Assert.True(_viewer.NextCommand.CanExecute(null));

    await _viewer.NextCommand.ExecuteAsync(null);

    Assert.Null(_viewer.PageError);
    Assert.Equal(PdfOf(sheets[1]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task Prefetch_PageFails_IsFetchedAgainOnlyWhenTheUserReachesIt()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 6);
    _apiClient.SetupSequence(c => c.GetPagePdfAsync(sheets[2], It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached.", (HttpStatusCode?)null))
      .ReturnsAsync(PdfOf(sheets[2]));
    await _viewer.OpenAsync(_bundleId, sheets[0]);

    await _viewer.NextCommand.ExecuteAsync(null);
    _apiClient.Verify(c => c.GetPagePdfAsync(sheets[2], It.IsAny<CancellationToken>()), Times.Once);

    await _viewer.NextCommand.ExecuteAsync(null);

    _apiClient.Verify(c => c.GetPagePdfAsync(sheets[2], It.IsAny<CancellationToken>()), Times.Exactly(2));
    Assert.Equal(PdfOf(sheets[2]), _viewer.CurrentPdf);
    Assert.Null(_viewer.PageError);
  }

  [Fact]
  public async Task OpenAsync_SheetListFails_ShowsTheErrorAndCannotFlip()
  {
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("Not found.", HttpStatusCode.NotFound));

    await _viewer.OpenAsync(_bundleId, _bundleId);

    Assert.True(_viewer.IsOpen);
    Assert.Equal("Not found.", _viewer.PageError);
    Assert.False(_viewer.IsLoading);
    Assert.False(_viewer.CanGoNext);
    Assert.False(_viewer.CanGoPrevious);
    Assert.Equal(string.Empty, _viewer.PageLabel);
    Assert.Empty(_viewer.Thumbnails);
    _apiClient.Verify(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task OpenAsync_BundleWithoutSheets_ShowsNoPages()
  {
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(_bundleId, "Empty.pdf", []));

    await _viewer.OpenAsync(_bundleId, _bundleId);

    Assert.Equal(ViewerViewModel.NoPagesMessage, _viewer.PageError);
    Assert.False(_viewer.CanGoNext);
  }

  [Fact]
  public async Task OpenAsync_AnswerForAnOlderBundle_IsDropped()
  {
    Guid oldBundle = Guid.NewGuid();
    TaskCompletionSource<BundleSheets> oldAnswer = new();
    _apiClient.Setup(c => c.GetBundleSheetsAsync(oldBundle, It.IsAny<CancellationToken>())).Returns(oldAnswer.Task);
    List<Guid> sheets = SetupBundle("New.pdf", 2);

    Task openingOld = _viewer.OpenAsync(oldBundle, oldBundle);
    await _viewer.OpenAsync(_bundleId, sheets[0]);
    oldAnswer.SetResult(new BundleSheets(oldBundle, "Old.pdf", [new BundleSheet(oldBundle, 0)]));
    await openingOld;

    Assert.Equal("New.pdf", _viewer.Title);
    Assert.Equal("Page 1 of 2", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[0]), _viewer.CurrentPdf);
    _apiClient.Verify(c => c.GetPagePdfAsync(oldBundle, It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task NextCommand_SlowPageArrivesAfterFlippingOn_IsDropped()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 3);
    TaskCompletionSource<byte[]> slow = new();
    _apiClient.Setup(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>())).Returns(slow.Task);

    Task opening = _viewer.OpenAsync(_bundleId, sheets[0]);
    await _viewer.NextCommand.ExecuteAsync(null);
    slow.SetResult([9, 9, 9]);
    await opening;

    Assert.Equal("Page 2 of 3", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[1]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task Close_WhileFetching_CancelsAndEmptiesTheViewer()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 2);
    CancellationToken passed = default;
    TaskCompletionSource<byte[]> page = new();
    _apiClient.Setup(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>()))
      .Callback<Guid, CancellationToken>((_, ct) =>
      {
        passed = ct;
        ct.Register(() => page.TrySetCanceled(ct));
      })
      .Returns(page.Task);
    Task opening = _viewer.OpenAsync(_bundleId, sheets[0]);

    _viewer.CloseCommand.Execute(null);
    await opening;

    Assert.True(passed.IsCancellationRequested);
    Assert.False(_viewer.IsOpen);
    Assert.Null(_viewer.CurrentPdf);
    Assert.False(_viewer.IsLoading);
    Assert.Null(_viewer.PageError);
    Assert.Equal(string.Empty, _viewer.Title);
    Assert.False(_viewer.CanGoNext);
  }

  [Fact]
  public async Task OpenAsync_Bundle_FillsThumbnailsInOrderAndMarksTheOpenedSheetCurrent()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 3);

    await _viewer.OpenAsync(_bundleId, sheets[1]);

    Assert.Collection(
      _viewer.Thumbnails,
      t => AssertThumbnail(t, sheets[0], "Page 1", isCurrent: false),
      t => AssertThumbnail(t, sheets[1], "Page 2", isCurrent: true),
      t => AssertThumbnail(t, sheets[2], "Page 3", isCurrent: false));
  }

  [Fact]
  public async Task OpenAsync_Bundle_FetchesEveryThumbnailOnceAndShowsItsImage()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 6);
    List<Guid> fetched = [];
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Callback<Guid, CancellationToken>((id, _) => fetched.Add(id))
      .ReturnsAsync((Guid id, CancellationToken _) => ThumbnailOf(id));

    await _viewer.OpenAsync(_bundleId, sheets[0]);
    await _viewer.NextCommand.ExecuteAsync(null);

    Assert.Equal(sheets, fetched);
    Assert.All(_viewer.Thumbnails, t => Assert.Equal(ThumbnailOf(t.SheetId), t.Image));
    Assert.All(_viewer.Thumbnails, t => Assert.False(t.HasFailed));
  }

  [Fact]
  public async Task OpenAsync_ManySheets_FetchesAtMostFourThumbnailsAtOnce()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 10);
    List<TaskCompletionSource<byte[]>> pending = [];
    List<Guid> fetched = [];
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Returns((Guid id, CancellationToken _) =>
      {
        lock (fetched)
        {
          fetched.Add(id);
          if (pending.Count < ViewerViewModel.ThumbnailConcurrency)
          {
            TaskCompletionSource<byte[]> answer = new();
            pending.Add(answer);
            return answer.Task;
          }
        }

        return Task.FromResult(ThumbnailOf(id));
      });

    Task opening = _viewer.OpenAsync(_bundleId, sheets[0]);

    Assert.Equal(ViewerViewModel.ThumbnailConcurrency, fetched.Count);
    foreach (TaskCompletionSource<byte[]> answer in pending.ToList())
    {
      answer.SetResult([1]);
    }

    await opening;
    Assert.Equal(sheets.Order(), fetched.Order());
  }

  [Fact]
  public async Task NavigationCommands_MoveTheCurrentThumbnail()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 4);
    await _viewer.OpenAsync(_bundleId, sheets[0]);

    await _viewer.NextCommand.ExecuteAsync(null);
    Assert.Equal([1], CurrentThumbnails());

    await _viewer.LastCommand.ExecuteAsync(null);
    Assert.Equal([3], CurrentThumbnails());

    await _viewer.PreviousCommand.ExecuteAsync(null);
    Assert.Equal([2], CurrentThumbnails());

    await _viewer.FirstCommand.ExecuteAsync(null);
    Assert.Equal([0], CurrentThumbnails());
  }

  [Fact]
  public async Task GoToPageCommand_Thumbnail_ShowsThatPageAndMarksItCurrent()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 5);
    await _viewer.OpenAsync(_bundleId, sheets[0]);

    await _viewer.GoToPageCommand.ExecuteAsync(_viewer.Thumbnails[3]);

    Assert.Equal("Page 4 of 5", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[3]), _viewer.CurrentPdf);
    Assert.Equal(3, _viewer.CurrentIndex);
    Assert.Equal([3], CurrentThumbnails());
    Assert.True(_viewer.CanGoNext);
  }

  [Fact]
  public async Task GoToPageCommand_NullOrItemOfAnotherBundle_StaysOnThePage()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 3);
    await _viewer.OpenAsync(_bundleId, sheets[0]);

    await _viewer.GoToPageCommand.ExecuteAsync(null);
    await _viewer.GoToPageCommand.ExecuteAsync(new ThumbnailItem(Guid.NewGuid(), 2));

    Assert.Equal("Page 1 of 3", _viewer.PageLabel);
    Assert.Equal([0], CurrentThumbnails());
  }

  [Fact]
  public async Task OpenAsync_ThumbnailFails_MarksItFailedWithoutPageErrorAndLoadsTheOthers()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 3);
    _apiClient.Setup(c => c.GetThumbnailAsync(sheets[1], It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException(ScriniumApiClient.ThumbnailNotAvailableMessage, HttpStatusCode.NotFound));

    await _viewer.OpenAsync(_bundleId, sheets[0]);
    await _viewer.NextCommand.ExecuteAsync(null);

    Assert.Null(_viewer.PageError);
    Assert.True(_viewer.Thumbnails[1].HasFailed);
    Assert.Null(_viewer.Thumbnails[1].Image);
    Assert.Equal(ThumbnailOf(sheets[0]), _viewer.Thumbnails[0].Image);
    Assert.Equal(ThumbnailOf(sheets[2]), _viewer.Thumbnails[2].Image);
    _apiClient.Verify(c => c.GetThumbnailAsync(sheets[1], It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Close_WhileThumbnailsLoad_CancelsThemAndEmptiesTheStrip()
  {
    List<Guid> sheets = SetupBundle("Invoice.pdf", 2);
    List<CancellationToken> passed = [];
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Returns((Guid _, CancellationToken ct) =>
      {
        passed.Add(ct);
        TaskCompletionSource<byte[]> answer = new();
        ct.Register(() => answer.TrySetCanceled(ct));
        return answer.Task;
      });
    Task opening = _viewer.OpenAsync(_bundleId, sheets[0]);
    ThumbnailItem first = _viewer.Thumbnails[0];

    _viewer.CloseCommand.Execute(null);
    await opening;

    Assert.Equal(2, passed.Count);
    Assert.All(passed, ct => Assert.True(ct.IsCancellationRequested));
    Assert.Empty(_viewer.Thumbnails);
    Assert.Null(first.Image);
    Assert.False(first.HasFailed);
  }

  [Fact]
  public async Task OpenAsync_AnotherBundle_ReplacesTheThumbnailsAndDropsLateAnswers()
  {
    Guid oldBundle = Guid.NewGuid();
    _apiClient.Setup(c => c.GetBundleSheetsAsync(oldBundle, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(oldBundle, "Old.pdf", [new BundleSheet(oldBundle, 0)]));
    List<Guid> sheets = SetupBundle("New.pdf", 2);
    TaskCompletionSource<byte[]> lateThumbnail = new();
    _apiClient.Setup(c => c.GetThumbnailAsync(oldBundle, It.IsAny<CancellationToken>())).Returns(lateThumbnail.Task);

    Task openingOld = _viewer.OpenAsync(oldBundle, oldBundle);
    ThumbnailItem oldItem = Assert.Single(_viewer.Thumbnails);
    await _viewer.OpenAsync(_bundleId, sheets[0]);
    lateThumbnail.SetResult([7, 7, 7]);
    await openingOld;

    Assert.Null(oldItem.Image);
    Assert.Equal(sheets, _viewer.Thumbnails.Select(t => t.SheetId));
    Assert.Equal(ThumbnailOf(sheets[0]), _viewer.Thumbnails[0].Image);
    Assert.Equal([0], CurrentThumbnails());
  }

  [Fact]
  public void Constructor_NullApiClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new ViewerViewModel(null!)); // null! tests the guard.
  }

  [Theory]
  [InlineData(0, 1, "Page 1 of 1")]
  [InlineData(4, 12, "Page 5 of 12")]
  public void DescribePage_IndexAndCount_IsOneBased(int index, int count, string expected)
  {
    Assert.Equal(expected, ViewerViewModel.DescribePage(index, count));
  }

  // Each sheet's PDF is the first 4 bytes of its id, so tests can tell pages apart.
  private static byte[] PdfOf(Guid sheetId) => sheetId.ToByteArray()[..4];

  // Each sheet's thumbnail is the last 4 bytes of its id.
  private static byte[] ThumbnailOf(Guid sheetId) => sheetId.ToByteArray()[^4..];

  private List<Guid> SetupBundle(string name, int count)
  {
    List<Guid> sheets = [_bundleId, .. Enumerable.Range(1, count - 1).Select(_ => Guid.NewGuid())];
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(_bundleId, name, sheets.Select((id, i) => new BundleSheet(id, i)).ToList()));
    _apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => ThumbnailOf(id));
    return sheets;
  }

  private static void AssertThumbnail(ThumbnailItem item, Guid sheetId, string label, bool isCurrent)
  {
    Assert.Equal(sheetId, item.SheetId);
    Assert.Equal(label, item.Label);
    Assert.Equal(isCurrent, item.IsCurrent);
  }

  private List<int> CurrentThumbnails() => _viewer.Thumbnails.Where(t => t.IsCurrent).Select(t => t.Index).ToList();

  private List<Guid> RecordFetches()
  {
    List<Guid> fetched = [];
    _apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Callback<Guid, CancellationToken>((id, _) => fetched.Add(id))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
    return fetched;
  }
}