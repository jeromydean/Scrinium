using System.Net;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class DocumentViewModelTests : IDisposable
{
  private readonly Mock<IScriniumApiClient> _apiClient = new();
  private readonly Guid _bundleId = Guid.NewGuid();
  private readonly DocumentViewModel _viewer;

  public DocumentViewModelTests()
  {
    _viewer = new DocumentViewModel(_apiClient.Object, _bundleId);
  }

  public void Dispose() => _viewer.Dispose();

  [Fact]
  public async Task OpenAsync_SheetInBundle_ShowsThatPageWithTitleAndLabel()
  {
    List<Guid> sheets = SetupBundle(10423, 5);

    await _viewer.OpenAsync(sheets[2]);

    Assert.Equal(_bundleId, _viewer.BundleId);
    Assert.Equal("Document 10423", _viewer.Title);
    Assert.Equal("Sheet 3 of 5", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[2]), _viewer.CurrentPdf);
    Assert.Equal(2, _viewer.CurrentIndex);
    Assert.False(_viewer.IsLoading);
    Assert.Null(_viewer.PageError);
  }

  [Fact]
  public async Task OpenAsync_SheetNotInBundle_StartsAtTheRoot()
  {
    List<Guid> sheets = SetupBundle(10423, 3);

    await _viewer.OpenAsync(Guid.NewGuid());

    Assert.Equal("Sheet 1 of 3", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[0]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task OpenAsync_WhileLoading_IsLoadingWithoutPage()
  {
    List<Guid> sheets = SetupBundle(10423, 1);
    TaskCompletionSource<byte[]> page = new();
    _apiClient.Setup(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>())).Returns(page.Task);

    Task opening = _viewer.OpenAsync(sheets[0]);

    Assert.True(_viewer.IsLoading);
    Assert.Null(_viewer.CurrentPdf);
    Assert.Equal("Sheet 1 of 1", _viewer.PageLabel);
    page.SetResult([42]);
    await opening;
    Assert.False(_viewer.IsLoading);
    Assert.Equal([42], _viewer.CurrentPdf);
  }

  [Fact]
  public async Task NavigationCommands_FlipThroughTheBundleAndStopAtBothEnds()
  {
    List<Guid> sheets = SetupBundle(10423, 4);
    await _viewer.OpenAsync(sheets[0]);
    Assert.False(_viewer.CanGoPrevious);
    Assert.False(_viewer.PreviousCommand.CanExecute(null));
    Assert.False(_viewer.FirstCommand.CanExecute(null));
    Assert.True(_viewer.CanGoNext);

    await _viewer.NextCommand.ExecuteAsync(null);
    Assert.Equal("Sheet 2 of 4", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[1]), _viewer.CurrentPdf);

    await _viewer.LastCommand.ExecuteAsync(null);
    Assert.Equal("Sheet 4 of 4", _viewer.PageLabel);
    Assert.False(_viewer.CanGoNext);
    Assert.False(_viewer.NextCommand.CanExecute(null));
    Assert.False(_viewer.LastCommand.CanExecute(null));
    Assert.True(_viewer.CanGoPrevious);

    await _viewer.PreviousCommand.ExecuteAsync(null);
    Assert.Equal("Sheet 3 of 4", _viewer.PageLabel);

    await _viewer.FirstCommand.ExecuteAsync(null);
    Assert.Equal("Sheet 1 of 4", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[0]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task OpenAsync_OnePageBundle_CannotFlip()
  {
    List<Guid> sheets = SetupBundle(5, 1);

    await _viewer.OpenAsync(sheets[0]);

    Assert.Equal("Sheet 1 of 1", _viewer.PageLabel);
    Assert.False(_viewer.CanGoPrevious);
    Assert.False(_viewer.CanGoNext);
    Assert.False(_viewer.NextCommand.CanExecute(null));
    Assert.False(_viewer.PreviousCommand.CanExecute(null));
  }

  [Fact]
  public async Task OpenAsync_InTheMiddle_PrefetchesTheNextThreeAndThePreviousOneOnly()
  {
    List<Guid> sheets = SetupBundle(10423, 8);
    List<Guid> fetched = RecordFetches();

    await _viewer.OpenAsync(sheets[2]);

    Assert.Equal([sheets[2], sheets[3], sheets[4], sheets[5], sheets[1]], fetched);
  }

  [Fact]
  public async Task NextCommand_PageAlreadyPrefetched_IsNotFetchedAgain()
  {
    List<Guid> sheets = SetupBundle(10423, 3);
    await _viewer.OpenAsync(sheets[0]);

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
    List<Guid> sheets = SetupBundle(6, 15);
    await _viewer.OpenAsync(sheets[0]);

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
    List<Guid> sheets = SetupBundle(10423, 3);
    _apiClient.Setup(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("This sheet isn't available.", HttpStatusCode.NotFound));

    await _viewer.OpenAsync(sheets[0]);

    Assert.Equal("This sheet isn't available.", _viewer.PageError);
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
    List<Guid> sheets = SetupBundle(10423, 6);
    _apiClient.SetupSequence(c => c.GetPagePdfAsync(sheets[2], It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached.", (HttpStatusCode?)null))
      .ReturnsAsync(PdfOf(sheets[2]));
    await _viewer.OpenAsync(sheets[0]);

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

    await _viewer.OpenAsync(_bundleId);

    Assert.Equal("Not found.", _viewer.PageError);
    Assert.Equal(DocumentViewModel.PendingTitle, _viewer.Title);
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
      .ReturnsAsync(new BundleSheets(_bundleId, 3, []));

    await _viewer.OpenAsync(_bundleId);

    Assert.Equal(DocumentViewModel.NoPagesMessage, _viewer.PageError);
    Assert.False(_viewer.CanGoNext);
  }

  [Fact]
  public async Task OpenAsync_AgainWhileTheSheetListLoads_StartsAtTheLaterSheetAndFetchesTheListOnce()
  {
    List<Guid> sheets = SetupBundle(2, 3);
    TaskCompletionSource<BundleSheets> answer = new();
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>())).Returns(answer.Task);

    Task first = _viewer.OpenAsync(sheets[0]);
    Task second = _viewer.OpenAsync(sheets[2]);
    answer.SetResult(new BundleSheets(_bundleId, 2, sheets.Select((id, i) => new BundleSheet(id, i + 1)).ToList()));
    await Task.WhenAll(first, second);

    Assert.Equal("Sheet 3 of 3", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[2]), _viewer.CurrentPdf);
    _apiClient.Verify(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task OpenAsync_AlreadyShown_GoesToTheSheetWithoutFetchingTheListAgain()
  {
    List<Guid> sheets = SetupBundle(2, 4);
    await _viewer.OpenAsync(sheets[0]);

    await _viewer.OpenAsync(sheets[3]);

    Assert.Equal("Sheet 4 of 4", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[3]), _viewer.CurrentPdf);
    Assert.Equal([3], CurrentThumbnails());
    _apiClient.Verify(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task OpenAsync_AlreadyShownAndSheetNotInBundle_StaysOnThePage()
  {
    List<Guid> sheets = SetupBundle(2, 3);
    await _viewer.OpenAsync(sheets[1]);

    await _viewer.OpenAsync(Guid.NewGuid());

    Assert.Equal("Sheet 2 of 3", _viewer.PageLabel);
  }

  [Fact]
  public async Task OpenAsync_AfterTheSheetListFailed_FetchesItAgain()
  {
    List<Guid> sheets = SetupBundle(2, 2);
    _apiClient.SetupSequence(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached.", (HttpStatusCode?)null))
      .ReturnsAsync(new BundleSheets(_bundleId, 2, sheets.Select((id, i) => new BundleSheet(id, i + 1)).ToList()));
    await _viewer.OpenAsync(sheets[0]);
    Assert.Equal("The API cannot be reached.", _viewer.PageError);

    await _viewer.OpenAsync(sheets[1]);

    Assert.Null(_viewer.PageError);
    Assert.Equal("Sheet 2 of 2", _viewer.PageLabel);
  }

  [Fact]
  public async Task NextCommand_SlowPageArrivesAfterFlippingOn_IsDropped()
  {
    List<Guid> sheets = SetupBundle(10423, 3);
    TaskCompletionSource<byte[]> slow = new();
    _apiClient.Setup(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>())).Returns(slow.Task);

    Task opening = _viewer.OpenAsync(sheets[0]);
    await _viewer.NextCommand.ExecuteAsync(null);
    slow.SetResult([9, 9, 9]);
    await opening;

    Assert.Equal("Sheet 2 of 3", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[1]), _viewer.CurrentPdf);
  }

  [Fact]
  public async Task Dispose_WhileFetching_CancelsTheFetchAndDropsTheAnswer()
  {
    List<Guid> sheets = SetupBundle(10423, 2);
    CancellationToken passed = default;
    TaskCompletionSource<byte[]> page = new();
    _apiClient.Setup(c => c.GetPagePdfAsync(sheets[0], It.IsAny<CancellationToken>()))
      .Callback<Guid, CancellationToken>((_, ct) =>
      {
        passed = ct;
        ct.Register(() => page.TrySetCanceled(ct));
      })
      .Returns(page.Task);
    Task opening = _viewer.OpenAsync(sheets[0]);

    _viewer.Dispose();
    await opening;

    Assert.True(passed.IsCancellationRequested);
    Assert.Null(_viewer.CurrentPdf);
    Assert.Null(_viewer.PageError);
  }

  [Fact]
  public async Task Dispose_WhileTheSheetListLoads_DropsTheAnswer()
  {
    TaskCompletionSource<BundleSheets> answer = new();
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>())).Returns(answer.Task);
    Task opening = _viewer.OpenAsync(_bundleId);

    _viewer.Dispose();
    answer.SetResult(new BundleSheets(_bundleId, 2, [new BundleSheet(_bundleId, 1)]));
    await opening;

    Assert.Equal(DocumentViewModel.PendingTitle, _viewer.Title);
    Assert.Empty(_viewer.Thumbnails);
    _apiClient.Verify(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task NextCommand_AfterDispose_FetchesNothing()
  {
    List<Guid> sheets = SetupBundle(2, 6);
    await _viewer.OpenAsync(sheets[0]);
    _apiClient.Invocations.Clear();

    _viewer.Dispose();
    await _viewer.NextCommand.ExecuteAsync(null);

    _apiClient.Verify(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task OpenAsync_Bundle_FillsThumbnailsInOrderAndMarksTheOpenedSheetCurrent()
  {
    List<Guid> sheets = SetupBundle(10423, 3);

    await _viewer.OpenAsync(sheets[1]);

    Assert.Collection(
      _viewer.Thumbnails,
      t => AssertThumbnail(t, sheets[0], "Sheet 1", isCurrent: false),
      t => AssertThumbnail(t, sheets[1], "Sheet 2", isCurrent: true),
      t => AssertThumbnail(t, sheets[2], "Sheet 3", isCurrent: false));
  }

  [Fact]
  public async Task OpenAsync_Bundle_FetchesNoThumbnailUntilItsEntryIsOnScreen()
  {
    List<Guid> sheets = SetupBundle(10423, 6);

    await _viewer.OpenAsync(sheets[0]);

    _apiClient.Verify(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    Assert.All(_viewer.Thumbnails, t => Assert.Null(t.Image));
  }

  [Fact]
  public async Task ShowThumbnail_EntriesOnScreen_FetchesOnlyThoseOnceAndShowsTheirImages()
  {
    List<Guid> sheets = SetupBundle(10423, 6);
    List<Guid> fetched = [];
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Callback<Guid, CancellationToken>((id, _) => fetched.Add(id))
      .ReturnsAsync((Guid id, CancellationToken _) => ThumbnailOf(id));
    await _viewer.OpenAsync(sheets[0]);

    foreach (ThumbnailItem item in _viewer.Thumbnails.Take(3))
    {
      _viewer.ShowThumbnail(item);
    }

    await _viewer.ThumbnailLoader.WhenIdleAsync();
    Assert.Equal(sheets.Take(3).Order(), fetched.Order());
    Assert.All(_viewer.Thumbnails.Take(3), t => Assert.Equal(ThumbnailOf(t.SheetId), t.Image));
    Assert.All(_viewer.Thumbnails.Skip(3), t => Assert.Null(t.Image));
  }

  [Fact]
  public async Task HideThumbnail_EntryLeftTheScreen_LetsGoOfItsImageAndShowsItAgainFromTheCache()
  {
    List<Guid> sheets = SetupBundle(10423, 2);
    await _viewer.OpenAsync(sheets[0]);
    ThumbnailItem item = _viewer.Thumbnails[1];
    _viewer.ShowThumbnail(item);
    await _viewer.ThumbnailLoader.WhenIdleAsync();

    _viewer.HideThumbnail(item);
    Assert.Null(item.Image);
    _viewer.ShowThumbnail(item);

    Assert.Equal(ThumbnailOf(sheets[1]), item.Image);
    _apiClient.Verify(c => c.GetThumbnailAsync(sheets[1], It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ShowThumbnail_ManyEntries_FetchesAtMostFourAtOnce()
  {
    List<Guid> sheets = SetupBundle(10423, 10);
    List<TaskCompletionSource<byte[]>> pending = [];
    List<Guid> fetched = [];
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Returns((Guid id, CancellationToken _) =>
      {
        lock (fetched)
        {
          fetched.Add(id);
          if (pending.Count < DocumentViewModel.ThumbnailConcurrency)
          {
            TaskCompletionSource<byte[]> answer = new();
            pending.Add(answer);
            return answer.Task;
          }
        }

        return Task.FromResult(ThumbnailOf(id));
      });
    await _viewer.OpenAsync(sheets[0]);

    foreach (ThumbnailItem item in _viewer.Thumbnails)
    {
      _viewer.ShowThumbnail(item);
    }

    Assert.Equal(DocumentViewModel.ThumbnailConcurrency, fetched.Count);
    foreach (TaskCompletionSource<byte[]> answer in pending.ToList())
    {
      answer.SetResult([1]);
    }

    await _viewer.ThumbnailLoader.WhenIdleAsync();
    Assert.Equal(sheets.Order(), fetched.Order());
  }

  [Fact]
  public async Task NavigationCommands_MoveTheCurrentThumbnail()
  {
    List<Guid> sheets = SetupBundle(10423, 4);
    await _viewer.OpenAsync(sheets[0]);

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
    List<Guid> sheets = SetupBundle(10423, 5);
    await _viewer.OpenAsync(sheets[0]);

    await _viewer.GoToPageCommand.ExecuteAsync(_viewer.Thumbnails[3]);

    Assert.Equal("Sheet 4 of 5", _viewer.PageLabel);
    Assert.Equal(PdfOf(sheets[3]), _viewer.CurrentPdf);
    Assert.Equal(3, _viewer.CurrentIndex);
    Assert.Equal([3], CurrentThumbnails());
    Assert.True(_viewer.CanGoNext);
  }

  [Fact]
  public async Task GoToPageCommand_NullOrItemOfAnotherBundle_StaysOnThePage()
  {
    List<Guid> sheets = SetupBundle(10423, 3);
    await _viewer.OpenAsync(sheets[0]);

    await _viewer.GoToPageCommand.ExecuteAsync(null);
    await _viewer.GoToPageCommand.ExecuteAsync(new ThumbnailItem(Guid.NewGuid(), 2));

    Assert.Equal("Sheet 1 of 3", _viewer.PageLabel);
    Assert.Equal([0], CurrentThumbnails());
  }

  [Fact]
  public async Task ShowThumbnail_ThumbnailFails_MarksItFailedWithoutPageErrorAndLoadsTheOthers()
  {
    List<Guid> sheets = SetupBundle(10423, 3);
    _apiClient.Setup(c => c.GetThumbnailAsync(sheets[1], It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException(ScriniumApiClient.ThumbnailNotAvailableMessage, HttpStatusCode.NotFound));
    await _viewer.OpenAsync(sheets[0]);

    foreach (ThumbnailItem item in _viewer.Thumbnails)
    {
      _viewer.ShowThumbnail(item);
    }

    await _viewer.ThumbnailLoader.WhenIdleAsync();
    Assert.Null(_viewer.PageError);
    Assert.True(_viewer.Thumbnails[1].HasFailed);
    Assert.Null(_viewer.Thumbnails[1].Image);
    Assert.Equal(ThumbnailOf(sheets[0]), _viewer.Thumbnails[0].Image);
    Assert.Equal(ThumbnailOf(sheets[2]), _viewer.Thumbnails[2].Image);
    _apiClient.Verify(c => c.GetThumbnailAsync(sheets[1], It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Dispose_WhileThumbnailsLoad_CancelsThem()
  {
    List<Guid> sheets = SetupBundle(10423, 2);
    List<CancellationToken> passed = [];
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .Returns((Guid _, CancellationToken ct) =>
      {
        passed.Add(ct);
        TaskCompletionSource<byte[]> answer = new();
        ct.Register(() => answer.TrySetCanceled(ct));
        return answer.Task;
      });
    await _viewer.OpenAsync(sheets[0]);
    ThumbnailItem first = _viewer.Thumbnails[0];
    _viewer.ShowThumbnail(first);
    _viewer.ShowThumbnail(_viewer.Thumbnails[1]);

    _viewer.Dispose();

    Assert.Equal(2, passed.Count);
    Assert.All(passed, ct => Assert.True(ct.IsCancellationRequested));
    Assert.Null(first.Image);
    Assert.False(first.HasFailed);
  }

  [Fact]
  public async Task Dispose_LateThumbnail_IsDropped()
  {
    List<Guid> sheets = SetupBundle(2, 1);
    TaskCompletionSource<byte[]> lateThumbnail = new();
    _apiClient.Setup(c => c.GetThumbnailAsync(sheets[0], It.IsAny<CancellationToken>())).Returns(lateThumbnail.Task);
    await _viewer.OpenAsync(sheets[0]);
    ThumbnailItem item = Assert.Single(_viewer.Thumbnails);
    _viewer.ShowThumbnail(item);

    _viewer.Dispose();
    lateThumbnail.SetResult([7, 7, 7]);
    await _viewer.ThumbnailLoader.WhenIdleAsync();

    Assert.Null(item.Image);
    Assert.False(item.HasFailed);
  }

  [Fact]
  public async Task ShowThumbnail_AfterDispose_FetchesNothing()
  {
    List<Guid> sheets = SetupBundle(2, 2);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.Dispose();

    _viewer.ShowThumbnail(_viewer.Thumbnails[1]);

    _apiClient.Verify(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void Constructor_NullApiClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new DocumentViewModel(null!, Guid.NewGuid())); // null! tests the guard.
  }

  [Theory]
  [InlineData(0, 1, "Sheet 1 of 1")]
  [InlineData(4, 12, "Sheet 5 of 12")]
  public void DescribePage_IndexAndCount_IsOneBased(int index, int count, string expected)
  {
    Assert.Equal(expected, DocumentViewModel.DescribePage(index, count));
  }

  // UI-19: page moves the user makes are reported for linked paging; others aren't.
  [Fact]
  public async Task PageFlipped_UserMoves_ReportsHowManyPagesEachMoved()
  {
    List<Guid> sheets = SetupBundle(10423, 6);
    await _viewer.OpenAsync(sheets[0]);
    List<int> deltas = [];
    _viewer.PageFlipped += (_, e) => deltas.Add(e.Delta);

    await _viewer.NextCommand.ExecuteAsync(null);
    await _viewer.LastCommand.ExecuteAsync(null);
    _viewer.PageBoxText = "3";
    await _viewer.GoToPageBoxAsync();
    await _viewer.GoToPageCommand.ExecuteAsync(_viewer.Thumbnails[2]);
    await _viewer.FirstCommand.ExecuteAsync(null);

    Assert.Equal([1, 4, -3, -2], deltas);
  }

  [Fact]
  public async Task PageFlipped_OpenAtAnotherSheetOrMoveTo_IsNotRaised()
  {
    List<Guid> sheets = SetupBundle(10423, 6);
    int raised = 0;
    _viewer.PageFlipped += (_, _) => raised++;

    await _viewer.OpenAsync(sheets[2]);
    await _viewer.OpenAsync(sheets[4]);
    await _viewer.MoveToAsync(1);

    Assert.Equal(0, raised);
    Assert.Equal(1, _viewer.CurrentIndex);
    Assert.Equal("2", _viewer.PageBoxText);
  }

  [Theory]
  [InlineData(-1)]
  [InlineData(6)]
  public async Task MoveToAsync_NotAPage_ThrowsArgumentOutOfRangeException(int index)
  {
    List<Guid> sheets = SetupBundle(10423, 6);
    await _viewer.OpenAsync(sheets[0]);

    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _viewer.MoveToAsync(index));
  }

  [Fact]
  public async Task MoveToAsync_BeforeTheSheetListArrives_DoesNothing()
  {
    await _viewer.MoveToAsync(3);

    Assert.Equal(0, _viewer.CurrentIndex);
    _apiClient.Verify(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  // Each sheet's PDF is the first 4 bytes of its id, so tests can tell pages apart.
  [Fact]
  public async Task OpenAsync_InspectorFactsArrive_TitleBecomesNumberAndFileTitleWithTheFullTitleForTheTooltip()
  {
    List<Guid> sheets = SetupBundle(10423, 2);
    _apiClient.Setup(c => c.GetBundleDetailsAsync(_bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleDetails(
      _bundleId, 10423, "Lease agreement", "Lease agreement", DateTimeOffset.UnixEpoch, BundleDetails.CreatedByYou, 2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 10, 2)], new PageTextCounts(2, 0, 0), new AccessSummary(0, 0, 1, 0)));
    _apiClient.Setup(c => c.GetBundleMetadataAsync(_bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleMetadata(_bundleId, []));

    await _viewer.OpenAsync(sheets[0]);

    Assert.Equal("10423 · Lease agreement", _viewer.Title);
    Assert.Equal("Lease agreement", _viewer.FullTitle);
  }

  [Fact]
  public async Task OpenAsync_InspectorFactsFail_KeepsTheNumberTitle()
  {
    List<Guid> sheets = SetupBundle(10423, 2);
    _apiClient.Setup(c => c.GetBundleDetailsAsync(_bundleId, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("Not found.", HttpStatusCode.NotFound));

    await _viewer.OpenAsync(sheets[0]);

    Assert.Equal("Document 10423", _viewer.Title);
    Assert.Equal("Document 10423", _viewer.FullTitle);
  }

  [Fact]
  public async Task DetailsPanel_OpenWithTheTextTab_TheInspectorFollowsThePage()
  {
    List<Guid> sheets = SetupBundle(10423, 3);
    _apiClient.Setup(c => c.GetSheetTextAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => new SheetText(id, "Text of " + id, SheetText.TextLayerSource));
    await _viewer.OpenAsync(sheets[0]);

    _viewer.DetailsPanel.Toggle();
    await _viewer.Inspector.SelectTabCommand.ExecuteAsync(Inspecting.InspectorTab.Text);
    Assert.True(_viewer.Inspector.IsActive);
    Assert.Equal("Text of " + sheets[0], _viewer.Inspector.PageText);

    await _viewer.NextCommand.ExecuteAsync(null);

    Assert.Equal(sheets[1], _viewer.Inspector.CurrentSheetId);
    Assert.Equal("Text of " + sheets[1], _viewer.Inspector.PageText);
  }

  // UI-38: flyout or docked, the inspector loads while its panel is open.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void DetailsPanel_OpenedThenClosed_TheInspectorIsActiveMeanwhile(bool pinned)
  {
    if (pinned)
    {
      _viewer.DetailsPanel.TogglePin();
    }
    else
    {
      _viewer.DetailsPanel.Toggle();
    }

    Assert.Equal(pinned, _viewer.DetailsPanel.IsDocked);
    Assert.True(_viewer.Inspector.IsActive);

    _viewer.DetailsPanel.Toggle();

    Assert.False(_viewer.Inspector.IsActive);
  }

  [Fact]
  public void Panels_New_OnlyPagesIsPinnedAndOpen()
  {
    Assert.True(_viewer.PagesPanel.IsDocked);
    Assert.False(_viewer.DetailsPanel.IsPinned);
    Assert.False(_viewer.DetailsPanel.IsOpen);
  }

  [Fact]
  public void Panels_SecondFlyoutOpened_ClosesTheFirst()
  {
    _viewer.PagesPanel.TogglePin();
    Assert.True(_viewer.PagesPanel.IsFlyout);

    _viewer.DetailsPanel.Toggle();
    Assert.True(_viewer.DetailsPanel.IsFlyout);
    Assert.False(_viewer.PagesPanel.IsOpen);

    _viewer.PagesPanel.Toggle();
    Assert.True(_viewer.PagesPanel.IsFlyout);
    Assert.False(_viewer.DetailsPanel.IsOpen);
  }

  [Fact]
  public void Panels_FlyoutOpenedBesideADockedPanel_LeavesTheDockedOneOpen()
  {
    _viewer.DetailsPanel.Toggle();

    Assert.True(_viewer.DetailsPanel.IsFlyout);
    Assert.True(_viewer.PagesPanel.IsDocked);
  }

  [Fact]
  public void DismissFlyouts_DockedAndFlyout_ClosesOnlyTheFlyout()
  {
    _viewer.DetailsPanel.Toggle();

    _viewer.DismissFlyouts();

    Assert.False(_viewer.DetailsPanel.IsOpen);
    Assert.True(_viewer.PagesPanel.IsDocked);
  }

  [Fact]
  public void CloseFlyouts_CalledTwice_ReportsWhetherOneWasClosed()
  {
    _viewer.DetailsPanel.Toggle();

    Assert.True(_viewer.CloseFlyouts());
    Assert.False(_viewer.CloseFlyouts());
    Assert.False(_viewer.DetailsPanel.IsOpen);
  }

  private static byte[] PdfOf(Guid sheetId) => sheetId.ToByteArray()[..4];

  // Each sheet's thumbnail is the last 4 bytes of its id.
  private static byte[] ThumbnailOf(Guid sheetId) => sheetId.ToByteArray()[^4..];

  private List<Guid> SetupBundle(long documentNumber, int count)
  {
    List<Guid> sheets = [_bundleId, .. Enumerable.Range(1, count - 1).Select(_ => Guid.NewGuid())];
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(_bundleId, documentNumber, sheets.Select((id, i) => new BundleSheet(id, i + 1)).ToList()));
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