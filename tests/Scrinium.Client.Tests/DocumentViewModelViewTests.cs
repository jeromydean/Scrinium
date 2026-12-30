using System.Net;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-18 / VIEW-2: the document tab's view: page box, zoom, rotation, find, strip markers, OCR text.
public sealed class DocumentViewModelViewTests : IDisposable
{
  private const long DocumentNumber = 10423;

  private readonly Mock<IScriniumApiClient> _apiClient = new();
  private readonly Guid _bundleId = Guid.NewGuid();
  private readonly DocumentViewModel _viewer;

  public DocumentViewModelViewTests()
  {
    _viewer = new DocumentViewModel(_apiClient.Object, _bundleId);
  }

  public void Dispose() => _viewer.Dispose();

  [Fact]
  public async Task OpenAsync_Bundle_FillsThePageBoxAndCount()
  {
    List<Guid> sheets = SetupBundle(12);

    await _viewer.OpenAsync(sheets[2]);

    Assert.Equal("3", _viewer.PageBoxText);
    Assert.Equal("/ 12", _viewer.PageCountText);
  }

  [Fact]
  public async Task GoToPageBoxAsync_PageInTheDocument_GoesThere()
  {
    List<Guid> sheets = SetupBundle(12);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.PageBoxText = " 7 ";

    bool moved = await _viewer.GoToPageBoxAsync();

    Assert.True(moved);
    Assert.Equal(6, _viewer.CurrentIndex);
    Assert.Equal("7", _viewer.PageBoxText);
    Assert.Equal("Sheet 7 of 12", _viewer.PageLabel);
  }

  [Theory]
  [InlineData("0")]
  [InlineData("13")]
  [InlineData("-1")]
  [InlineData("abc")]
  [InlineData("")]
  [InlineData("2.5")]
  public async Task GoToPageBoxAsync_NotAPageOfTheDocument_StaysAndPutsTheCurrentNumberBack(string typed)
  {
    List<Guid> sheets = SetupBundle(12);
    await _viewer.OpenAsync(sheets[3]);
    _viewer.PageBoxText = typed;

    bool moved = await _viewer.GoToPageBoxAsync();

    Assert.False(moved);
    Assert.Equal(3, _viewer.CurrentIndex);
    Assert.Equal("4", _viewer.PageBoxText);
  }

  [Fact]
  public async Task ResetPageBox_AfterTyping_PutsTheCurrentNumberBack()
  {
    List<Guid> sheets = SetupBundle(3);
    await _viewer.OpenAsync(sheets[1]);
    _viewer.PageBoxText = "9";

    _viewer.ResetPageBox();

    Assert.Equal("2", _viewer.PageBoxText);
  }

  [Fact]
  public void Zoom_New_IsFitWidthUprightWithNothingMarked()
  {
    Assert.Equal(ZoomOption.FitWidth, _viewer.Zoom);
    Assert.Equal(PageViewState.Default, _viewer.View);
    Assert.Equal(0, _viewer.Rotation);
    Assert.True(_viewer.PagesPanel.IsOpen);
  }

  [Fact]
  public void ZoomInCommand_FromAZoomLevel_StepsThroughTheLevelsAndStopsAt200()
  {
    _viewer.Zoom = ZoomOption.All[2];
    List<int> seen = [];

    while (_viewer.ZoomInCommand.CanExecute(null))
    {
      _viewer.ZoomInCommand.Execute(null);
      seen.Add(_viewer.Zoom.Percent);
    }

    Assert.Equal([125, 150, 200], seen);
    Assert.False(_viewer.CanZoomIn);
    Assert.True(_viewer.CanZoomOut);
  }

  [Fact]
  public void ZoomOutCommand_FromAZoomLevel_StepsThroughTheLevelsAndStopsAt50()
  {
    _viewer.Zoom = ZoomOption.All[2];
    List<int> seen = [];

    while (_viewer.ZoomOutCommand.CanExecute(null))
    {
      _viewer.ZoomOutCommand.Execute(null);
      seen.Add(_viewer.Zoom.Percent);
    }

    Assert.Equal([75, 50], seen);
    Assert.False(_viewer.CanZoomOut);
  }

  [Theory]
  [InlineData(87, 100, 75)]
  [InlineData(100, 125, 75)]
  [InlineData(30, 50, null)]
  [InlineData(240, null, 200)]
  public void ZoomCommands_UnderFitWidth_StepFromTheSizeTheViewerReported(int reported, int? larger, int? smaller)
  {
    _viewer.ReportPage(new PageInfo(reported, true, false, 0));

    Assert.Equal(reported, _viewer.ShownPercent);
    Assert.Equal(larger is not null, _viewer.ZoomInCommand.CanExecute(null));
    Assert.Equal(smaller is not null, _viewer.ZoomOutCommand.CanExecute(null));
    if (larger is int up)
    {
      _viewer.ZoomInCommand.Execute(null);
      Assert.Equal(up, _viewer.Zoom.Percent);
      _viewer.Zoom = ZoomOption.FitWidth;
    }

    if (smaller is int down)
    {
      _viewer.ZoomOutCommand.Execute(null);
      Assert.Equal(down, _viewer.Zoom.Percent);
    }
  }

  [Fact]
  public void ResetZoomCommand_AtAZoomLevel_GoesBackToFitWidth()
  {
    _viewer.Zoom = ZoomOption.All[5];

    _viewer.ResetZoomCommand.Execute(null);

    Assert.Equal(ZoomOption.FitWidth, _viewer.Zoom);
    Assert.Equal(ZoomFit.Width, _viewer.View.Fit);
  }

  [Fact]
  public void Zoom_PresetsAndFits_AreSentInTheView()
  {
    _viewer.Zoom = ZoomOption.All[3];
    Assert.Equal((ZoomFit.None, 125), (_viewer.View.Fit, _viewer.View.Percent));

    _viewer.Zoom = ZoomOption.FitPage;
    Assert.Equal(ZoomFit.Page, _viewer.View.Fit);
  }

  [Fact]
  public void ZoomOption_All_IsTheLevelsThenTheFits()
  {
    Assert.Equal(
      ["50%", "75%", "100%", "125%", "150%", "200%", "Fit width", "Fit page"],
      ZoomOption.All.Select(o => o.Label));
  }

  [Fact]
  public void RotateCommand_FourTimes_CyclesBackToUpright()
  {
    List<int> seen = [];

    for (int i = 0; i < 4; i++)
    {
      _viewer.RotateCommand.Execute(null);
      seen.Add(_viewer.View.Rotation);
    }

    Assert.Equal([90, 180, 270, 0], seen);
  }

  [Fact]
  public async Task ZoomAndRotation_FlippingPages_AreKept()
  {
    List<Guid> sheets = SetupBundle(3);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.Zoom = ZoomOption.All[4];
    _viewer.RotateCommand.Execute(null);
    PageViewState before = _viewer.View;

    await _viewer.NextCommand.ExecuteAsync(null);
    await _viewer.NextCommand.ExecuteAsync(null);

    Assert.Same(before, _viewer.View);
    Assert.Equal(150, _viewer.Zoom.Percent);
    Assert.Equal(90, _viewer.Rotation);
  }

  [Fact]
  public async Task SubmitFindCommand_Query_AsksForTheDocumentsMatchingPagesAndGoesToTheFirstFromHere()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor", sheets, 2, 5, 8);
    await _viewer.OpenAsync(sheets[3]);
    _viewer.FindText = "harbor";

    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    _apiClient.Verify(c => c.FindInDocumentAsync("harbor", DocumentNumber, It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal([2, 5, 8], _viewer.MatchingPageIndexes);
    Assert.Equal(5, _viewer.CurrentIndex);
    Assert.Equal("2 of 3", _viewer.FindStatus);
    Assert.Equal(["harbor"], _viewer.View.Marks);
  }

  [Fact]
  public async Task FindNextCommand_AtTheLastMatch_WrapsToTheFirst()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor", sheets, 2, 5, 8);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";
    await _viewer.SubmitFindCommand.ExecuteAsync(null);
    List<string> seen = [_viewer.FindStatus];

    for (int i = 0; i < 3; i++)
    {
      await _viewer.FindNextCommand.ExecuteAsync(null);
      seen.Add(_viewer.FindStatus);
    }

    Assert.Equal(["1 of 3", "2 of 3", "3 of 3", "1 of 3"], seen);
    Assert.Equal(2, _viewer.CurrentIndex);
  }

  [Fact]
  public async Task FindPreviousCommand_AtTheFirstMatch_WrapsToTheLast()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor", sheets, 2, 5, 8);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";
    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    await _viewer.FindPreviousCommand.ExecuteAsync(null);
    Assert.Equal((8, "3 of 3"), (_viewer.CurrentIndex, _viewer.FindStatus));
    await _viewer.FindPreviousCommand.ExecuteAsync(null);
    Assert.Equal((5, "2 of 3"), (_viewer.CurrentIndex, _viewer.FindStatus));
  }

  [Fact]
  public async Task SubmitFindCommand_SameQueryAgain_GoesToTheNextMatchWithoutAskingAgain()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor", sheets, 2, 5);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";
    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    Assert.Equal(5, _viewer.CurrentIndex);
    _apiClient.Verify(c => c.FindInDocumentAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task FindStatus_PageFlippedOffTheMatches_ShowsADashForThePosition()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor", sheets, 2, 5);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";
    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    await _viewer.NextCommand.ExecuteAsync(null);

    Assert.Equal(3, _viewer.CurrentIndex);
    Assert.Equal("– of 2", _viewer.FindStatus);
  }

  [Fact]
  public async Task SubmitFindCommand_NothingMatches_SaysNoMatchesAndStays()
  {
    List<Guid> sheets = SetupBundle(4);
    AnswerFind("zebra", sheets);
    await _viewer.OpenAsync(sheets[1]);
    _viewer.FindText = "zebra";

    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    Assert.Equal(DocumentViewModel.NoMatchesText, _viewer.FindStatus);
    Assert.Equal(1, _viewer.CurrentIndex);
    Assert.False(_viewer.FindNextCommand.CanExecute(null));
    Assert.False(_viewer.FindPreviousCommand.CanExecute(null));
    Assert.All(_viewer.Thumbnails, t => Assert.False(t.HasFindMark));
  }

  [Fact]
  public async Task SubmitFindCommand_NoHitAtAll_SaysNoMatches()
  {
    List<Guid> sheets = SetupBundle(4);
    _apiClient.Setup(c => c.FindInDocumentAsync("zebra", DocumentNumber, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(0, 0, 1, []));
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "zebra";

    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    Assert.Equal(DocumentViewModel.NoMatchesText, _viewer.FindStatus);
    Assert.Empty(_viewer.MatchingPageIndexes);
  }

  [Fact]
  public async Task SubmitFindCommand_BlankQuery_ClearsFindWithoutAsking()
  {
    List<Guid> sheets = SetupBundle(4);
    AnswerFind("harbor", sheets, 1);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";
    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    _viewer.FindText = "   ";
    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    Assert.Equal(string.Empty, _viewer.FindStatus);
    Assert.Empty(_viewer.View.Marks);
    Assert.All(_viewer.Thumbnails, t => Assert.Null(t.FindOrder));
    _apiClient.Verify(c => c.FindInDocumentAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SubmitFindCommand_ServerFails_ShowsTheErrorAsTheNote()
  {
    List<Guid> sheets = SetupBundle(4);
    _apiClient.Setup(c => c.FindInDocumentAsync("harbor", DocumentNumber, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The server could not search.", HttpStatusCode.InternalServerError));
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";

    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    Assert.Equal("The server could not search.", _viewer.FindNote);
    Assert.True(_viewer.HasFindNote);
    Assert.False(_viewer.IsFinding);
  }

  [Fact]
  public async Task FindText_ChangedWhileFindIsOnItsWay_DropsTheStaleAnswer()
  {
    List<Guid> sheets = SetupBundle(10);
    TaskCompletionSource<SearchPage> late = new();
    _apiClient.Setup(c => c.FindInDocumentAsync("harbor", DocumentNumber, It.IsAny<CancellationToken>())).Returns(late.Task);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";
    Task finding = _viewer.SubmitFindCommand.ExecuteAsync(null);

    _viewer.FindText = "harbor street";
    late.SetResult(PageOf(sheets, 4, 6));
    await finding;

    Assert.Empty(_viewer.MatchingPageIndexes);
    Assert.Equal(string.Empty, _viewer.FindStatus);
    Assert.Empty(_viewer.View.Marks);
    Assert.Equal(0, _viewer.CurrentIndex);
    Assert.All(_viewer.Thumbnails, t => Assert.Null(t.FindOrder));
    Assert.False(_viewer.IsFinding);
  }

  [Fact]
  public async Task FindText_ChangedAfterAnAnswer_ClearsTheMatchesAndMarks()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor", sheets, 2);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";
    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    _viewer.FindText = "harb";

    Assert.Empty(_viewer.MatchingPageIndexes);
    Assert.Equal(string.Empty, _viewer.FindStatus);
    Assert.Null(_viewer.Thumbnails[2].FindOrder);
  }

  [Fact]
  public async Task Find_MatchingPages_MarkTheStripInFindOrder()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor", sheets, 7, 2, 4);
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";

    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    Assert.Equal(
      [null, null, 1, null, 2, null, null, 3, null, null],
      _viewer.Thumbnails.Select(t => t.FindOrder));
    Assert.Equal("1", _viewer.Thumbnails[2].FindMarkText);
    Assert.Equal("3", _viewer.Thumbnails[7].FindMarkText);
  }

  [Fact]
  public async Task Find_MatchingPageNotInTheSheetList_IsPlacedByItsPageNumberOrDropped()
  {
    List<Guid> sheets = SetupBundle(5);
    _apiClient.Setup(c => c.FindInDocumentAsync("harbor", DocumentNumber, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, 1, [Hit([new MatchingPage(Guid.NewGuid(), 4), new MatchingPage(Guid.NewGuid(), 99)])]));
    await _viewer.OpenAsync(sheets[0]);
    _viewer.FindText = "harbor";

    await _viewer.SubmitFindCommand.ExecuteAsync(null);

    Assert.Equal([3], _viewer.MatchingPageIndexes);
  }

  [Fact]
  public async Task OpenAsync_FromASearch_FillsTheFindBoxAndFindsWithoutLeavingTheClickedPage()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor street", sheets, 2, 6, 9);

    await _viewer.OpenAsync(sheets[6], "  harbor street ");

    Assert.Equal("harbor street", _viewer.FindText);
    Assert.Equal(6, _viewer.CurrentIndex);
    Assert.Equal("2 of 3", _viewer.FindStatus);
    Assert.Equal(["harbor", "street"], _viewer.View.Marks);
  }

  [Fact]
  public async Task OpenAsync_AlreadyOpenFromAnotherSearch_FindsTheNewQuery()
  {
    List<Guid> sheets = SetupBundle(10);
    AnswerFind("harbor", sheets, 2);
    AnswerFind("lease", sheets, 4, 8);
    await _viewer.OpenAsync(sheets[2], "harbor");

    await _viewer.OpenAsync(sheets[8], "lease");

    Assert.Equal("lease", _viewer.FindText);
    Assert.Equal([4, 8], _viewer.MatchingPageIndexes);
    Assert.Equal("2 of 2", _viewer.FindStatus);
  }

  [Fact]
  public async Task OpenAsync_WithoutQuery_LeavesFindEmpty()
  {
    List<Guid> sheets = SetupBundle(3);

    await _viewer.OpenAsync(sheets[0], "  ");

    Assert.Equal(string.Empty, _viewer.FindText);
    _apiClient.Verify(c => c.FindInDocumentAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task FindNote_MatchingPageWithoutTextLayer_SaysThereIsNothingToMark()
  {
    List<Guid> sheets = SetupBundle(4);
    AnswerFind("harbor", sheets, 1);
    await _viewer.OpenAsync(sheets[1], "harbor");

    _viewer.ReportPage(new PageInfo(100, false, false, 0));

    Assert.Equal(DocumentViewModel.NoTextLayerNote, _viewer.FindNote);
    _viewer.ReportPage(new PageInfo(100, true, false, 1));
    Assert.Null(_viewer.FindNote);
  }

  [Fact]
  public async Task FindNote_PageWithoutTextLayerThatDoesNotMatch_SaysNothing()
  {
    List<Guid> sheets = SetupBundle(4);
    AnswerFind("harbor", sheets, 1);
    await _viewer.OpenAsync(sheets[0], "harbor");

    _viewer.ReportPage(new PageInfo(100, false, false, 0));

    Assert.Null(_viewer.FindNote);
  }

  [Fact]
  public async Task IsOcrPage_ViewerReportsAnOcrPage_IsSetUntilThePageChanges()
  {
    List<Guid> sheets = SetupBundle(3);
    await _viewer.OpenAsync(sheets[0]);

    _viewer.ReportPage(new PageInfo(100, true, true, 0));
    Assert.True(_viewer.IsOcrPage);
    await _viewer.NextCommand.ExecuteAsync(null);

    Assert.False(_viewer.IsOcrPage);
  }

  [Fact]
  public async Task ShowOcrText_FlippingPages_IsKeptAndSentInTheView()
  {
    List<Guid> sheets = SetupBundle(3);
    await _viewer.OpenAsync(sheets[0]);

    _viewer.ShowOcrText = true;
    await _viewer.NextCommand.ExecuteAsync(null);

    Assert.True(_viewer.ShowOcrText);
    Assert.True(_viewer.View.ShowOcrText);
  }

  [Fact]
  public void ReportPage_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => _viewer.ReportPage(null!)); // null! tests the guard.
  }

  [Theory]
  [InlineData(1, 6, "2 of 6")]
  [InlineData(-1, 6, "– of 6")]
  [InlineData(-1, 0, "No matches")]
  [InlineData(0, 1, "1 of 1")]
  public void DescribeFindPosition_PositionAndCount_ReadsLikeTheConcept(int position, int count, string expected)
  {
    Assert.Equal(expected, DocumentViewModel.DescribeFindPosition(position, count));
  }

  private List<Guid> SetupBundle(int count)
  {
    List<Guid> sheets = [_bundleId, .. Enumerable.Range(1, count - 1).Select(_ => Guid.NewGuid())];
    _apiClient.Setup(c => c.GetBundleSheetsAsync(_bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(_bundleId, DocumentNumber, sheets.Select((id, i) => new BundleSheet(id, i + 1)).ToList()));
    _apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => id.ToByteArray()[..4]);
    return sheets;
  }

  private void AnswerFind(string query, List<Guid> sheets, params int[] indexes)
  {
    _apiClient.Setup(c => c.FindInDocumentAsync(query, DocumentNumber, It.IsAny<CancellationToken>()))
      .ReturnsAsync(PageOf(sheets, indexes));
  }

  private SearchPage PageOf(List<Guid> sheets, params int[] indexes) =>
    new(1, 0, 1, [Hit(indexes.Select(i => new MatchingPage(sheets[i], i + 1)).ToList())]);

  private SearchHit Hit(List<MatchingPage> pages) =>
    new(_bundleId, _bundleId, 1, DocumentNumber, MatchingPages: pages, MatchingPageCount: pages.Count);
}