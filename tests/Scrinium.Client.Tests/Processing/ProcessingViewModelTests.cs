using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Metadata;
using Scrinium.Client.Processing;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Processing;

public sealed class ProcessingViewModelTests : IDisposable
{
  private readonly FakeTimeProvider _time = new(UploadTestData.UploadedAt);
  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly Mock<IAuthenticationService> _authentication = new();
  private readonly UploadViewModel _upload;
  private readonly ProcessingViewModel _viewModel;

  public ProcessingViewModelTests()
  {
    _authentication.SetupGet(a => a.IsSignedIn).Returns(true);
    _api.Setup(a => a.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(UploadTestData.List());
    _api.Setup(a => a.GetUploadAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid jobId, CancellationToken _) => new UploadDetails(UploadTestData.Entry(jobId: jobId), []));
    _upload = new UploadViewModel(_api.Object, new Mock<IFilePicker>().Object, new FakeTimeProvider(), new UploadChoiceViewModel(_api.Object, new MetadataLists(_api.Object, TimeProvider.System)));
    _viewModel = new ProcessingViewModel(_api.Object, _authentication.Object, _upload, _time);
  }

  [Fact]
  public async Task IsShown_SignedIn_ListsTheFirstPageWithItsCounts()
  {
    UploadEntry entry = UploadTestData.Entry("a.pdf");
    Answer(UploadListFilter.All, new UploadList([entry], "next-1", new UploadCounts(214, 7, 2, 41)));

    _viewModel.IsShown = true;
    await WaitUntilAsync(() => _viewModel.Rows.Count == 1);

    Assert.Equal(entry.JobId, _viewModel.Rows[0].JobId);
    Assert.Equal(("All  214", "In progress  7", "Failed  2", "Mine  41"), (_viewModel.AllTabText, _viewModel.InProgressTabText, _viewModel.FailedTabText, _viewModel.MineTabText));
    Assert.Equal((7, true, true, false), (_viewModel.InProgressCount, _viewModel.HasInProgress, _viewModel.HasMore, _viewModel.IsLoading));
    _api.Verify(a => a.ListUploadsAsync(UploadListFilter.All, null, ProcessingViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task IsShown_SomethingInProgress_RefreshesEveryTwoSeconds()
  {
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry(state: UploadEntry.ProcessingState)));
    _viewModel.IsShown = true;
    await WaitUntilAsync(() => ListCalls() == 1);

    _time.Advance(ProcessingViewModel.ActiveRefreshInterval);

    await WaitUntilAsync(() => ListCalls() == 2);
  }

  [Fact]
  public async Task IsShown_NothingInProgress_RefreshesEveryFifteenSeconds()
  {
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry(state: UploadEntry.ReadyState, stage: null, indexed: true)));
    _viewModel.IsShown = true;
    await WaitUntilAsync(() => ListCalls() == 1);

    _time.Advance(ProcessingViewModel.ActiveRefreshInterval);
    await Task.Yield();
    Assert.Equal(1, ListCalls());
    _time.Advance(ProcessingViewModel.IdleRefreshInterval - ProcessingViewModel.ActiveRefreshInterval);

    await WaitUntilAsync(() => ListCalls() == 2);
  }

  [Fact]
  public async Task IsShown_SetBackToFalse_StopsRefreshing()
  {
    _viewModel.IsShown = true;
    await WaitUntilAsync(() => ListCalls() == 1);

    _viewModel.IsShown = false;
    _time.Advance(ProcessingViewModel.IdleRefreshInterval * 2);
    await Task.Yield();

    Assert.Equal(1, ListCalls());
  }

  [Fact]
  public async Task RefreshAsync_SignedOut_AsksNothing()
  {
    _authentication.SetupGet(a => a.IsSignedIn).Returns(false);

    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    Assert.Equal(0, ListCalls());
  }

  [Fact]
  public async Task RefreshAsync_ApiProblem_SaysWhyAndKeepsTheRows()
  {
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry()));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);
    _api.Setup(a => a.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached."));

    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    Assert.Equal("The API cannot be reached.", _viewModel.LoadError);
    Assert.True(_viewModel.HasLoadError);
    Assert.Single(_viewModel.Rows);
    Assert.False(_viewModel.IsEmpty);
  }

  [Fact]
  public async Task RefreshAsync_Again_KeepsTheRowsAndTheSelectionInTheApisOrder()
  {
    UploadEntry older = UploadTestData.Entry("older.pdf");
    UploadEntry newer = UploadTestData.Entry("newer.pdf");
    Answer(UploadListFilter.All, UploadTestData.List(older));
    _api.Setup(a => a.GetUploadAsync(older.JobId, It.IsAny<CancellationToken>())).ReturnsAsync(new UploadDetails(older, []));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);
    UploadRowViewModel row = _viewModel.Rows[0];
    _viewModel.SelectedRow = row;
    Answer(UploadListFilter.All, UploadTestData.List(newer, older with { State = UploadEntry.ReadyState, Stage = null }));

    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    Assert.Equal(["newer.pdf", "older.pdf"], _viewModel.Rows.Select(r => r.FileName));
    Assert.Same(row, _viewModel.Rows[1]);
    Assert.Same(row, _viewModel.SelectedRow);
    Assert.False(row.IsProcessing);
  }

  [Fact]
  public async Task RefreshAsync_SelectedUploadNoLongerListed_ClearsTheSelection()
  {
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry()));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);
    _viewModel.SelectedRow = _viewModel.Rows[0];
    Answer(UploadListFilter.All, UploadTestData.List());

    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    Assert.Null(_viewModel.SelectedRow);
    Assert.False(_viewModel.Timeline.HasUpload);
    Assert.True(_viewModel.IsEmpty);
  }

  [Fact]
  public async Task RefreshAsync_ManyRowsShown_AsksForAsManyUpToTheLimit()
  {
    UploadEntry[] many = Enumerable.Range(0, 70).Select(i => UploadTestData.Entry($"{i}.pdf")).ToArray();
    Answer(UploadListFilter.All, UploadTestData.List(many));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    _api.Verify(a => a.ListUploadsAsync(UploadListFilter.All, null, 70, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SelectFilterCommand_Failed_ListsThatTabFromItsStart()
  {
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry("a.pdf")));
    Answer(UploadListFilter.Failed, UploadTestData.List(UploadTestData.Entry("b.pdf", state: UploadEntry.FailedState)));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);
    _viewModel.SelectedRow = _viewModel.Rows[0];

    await _viewModel.SelectFilterCommand.ExecuteAsync(UploadListFilter.Failed);

    Assert.Equal(UploadListFilter.Failed, _viewModel.Filter);
    Assert.Equal((false, true), (_viewModel.IsAllSelected, _viewModel.IsFailedSelected));
    Assert.Equal(["b.pdf"], _viewModel.Rows.Select(r => r.FileName));
    Assert.Null(_viewModel.SelectedRow);
  }

  [Fact]
  public async Task LoadMoreCommand_NextCursor_AppendsTheNextPage()
  {
    Answer(UploadListFilter.All, new UploadList([UploadTestData.Entry("a.pdf")], "cursor-1", new UploadCounts(2, 0, 0, 2)));
    _api.Setup(a => a.ListUploadsAsync(UploadListFilter.All, "cursor-1", ProcessingViewModel.PageSize, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList([UploadTestData.Entry("b.pdf")], null, new UploadCounts(2, 0, 0, 2)));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    await _viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(["a.pdf", "b.pdf"], _viewModel.Rows.Select(r => r.FileName));
    Assert.False(_viewModel.HasMore);
  }

  [Fact]
  public async Task LoadMoreCommand_NoMore_AsksNothing()
  {
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    await _viewModel.LoadMoreCommand.ExecuteAsync(null);

    Assert.Equal(1, ListCalls());
  }

  [Fact]
  public async Task RetryCommand_FailedOwnUpload_ShowsItRestartedAndRefreshes()
  {
    UploadEntry failed = UploadTestData.Entry(state: UploadEntry.FailedState);
    Answer(UploadListFilter.All, UploadTestData.List(failed));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);
    UploadEntry restarted = failed with { State = UploadEntry.ProcessingState, Error = null, CanRetry = false };
    _api.Setup(a => a.RetryUploadAsync(failed.JobId, It.IsAny<CancellationToken>())).ReturnsAsync(restarted);
    Answer(UploadListFilter.All, UploadTestData.List(restarted));

    await _viewModel.RetryCommand.ExecuteAsync(_viewModel.Rows[0]);

    Assert.True(_viewModel.Rows[0].IsProcessing);
    Assert.False(_viewModel.Rows[0].IsRetrying);
    Assert.Equal(2, ListCalls());
  }

  [Fact]
  public async Task RetryCommand_Refused_ShowsWhyOnTheRow()
  {
    UploadEntry failed = UploadTestData.Entry(state: UploadEntry.FailedState);
    Answer(UploadListFilter.All, UploadTestData.List(failed));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);
    _api.Setup(a => a.RetryUploadAsync(failed.JobId, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The upload is no longer failed."));

    await _viewModel.RetryCommand.ExecuteAsync(_viewModel.Rows[0]);

    Assert.Equal("The upload is no longer failed.", _viewModel.Rows[0].RetryError);
    Assert.True(_viewModel.Rows[0].CanRetry);
  }

  [Fact]
  public async Task RetryCommand_NotRetryable_AsksNothing()
  {
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry()));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    await _viewModel.RetryCommand.ExecuteAsync(_viewModel.Rows[0]);
    await _viewModel.RetryCommand.ExecuteAsync(null);

    _api.Verify(a => a.RetryUploadAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SelectedRow_Set_LoadsItsTimeline()
  {
    UploadEntry entry = UploadTestData.Entry();
    Answer(UploadListFilter.All, UploadTestData.List(entry));
    _api.Setup(a => a.GetUploadAsync(entry.JobId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadDetails(entry, [new UploadEvent(UploadTestData.UploadedAt, UploadEvent.ReceivedKind, "Received", null)]));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    _viewModel.SelectedRow = _viewModel.Rows[0];

    await WaitUntilAsync(() => _viewModel.Timeline.HasUpload);
    Assert.Equal("a.pdf", _viewModel.Timeline.Title);
    Assert.Equal(UploadText.Received, _viewModel.Timeline.Entries[0].Text);
  }

  [Fact]
  public async Task SelectedRow_DetailsFail_TimelineSaysWhy()
  {
    UploadEntry entry = UploadTestData.Entry();
    Answer(UploadListFilter.All, UploadTestData.List(entry));
    _api.Setup(a => a.GetUploadAsync(entry.JobId, It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The upload was not found."));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);

    _viewModel.SelectedRow = _viewModel.Rows[0];

    await WaitUntilAsync(() => _viewModel.Timeline.HasLoadError);
    Assert.Equal("The upload was not found.", _viewModel.Timeline.LoadError);
  }

  [Fact]
  public async Task OpenSelectedCommand_ReadyUpload_RaisesOpenRequested()
  {
    UploadEntry ready = UploadTestData.Entry(state: UploadEntry.ReadyState, stage: null, indexed: true);
    Answer(UploadListFilter.All, UploadTestData.List(ready));
    _api.Setup(a => a.GetUploadAsync(ready.JobId, It.IsAny<CancellationToken>())).ReturnsAsync(new UploadDetails(ready, []));
    await _viewModel.RefreshAsync(TestContext.Current.CancellationToken);
    _viewModel.SelectedRow = _viewModel.Rows[0];
    await WaitUntilAsync(() => _viewModel.Timeline.CanOpen);
    List<UploadEntry> opened = [];
    _viewModel.OpenRequested += (_, e) => opened.Add(e);

    _viewModel.OpenSelectedCommand.Execute(null);

    Assert.Equal([ready], opened);
  }

  [Fact]
  public void OpenSelectedCommand_NothingSelected_RaisesNothing()
  {
    int opened = 0;
    _viewModel.OpenRequested += (_, _) => opened++;

    _viewModel.OpenSelectedCommand.Execute(null);

    Assert.Equal(0, opened);
  }

  [Fact]
  public async Task UploadAccepted_WhileHidden_RefreshesAtOnce()
  {
    _api.Setup(a => a.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    _api.Setup(a => a.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Processing, null));

    await _upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new InMemoryUploadSource("a.pdf", [0x25, 0x50, 0x44, 0x46]) });

    await WaitUntilAsync(() => ListCalls() == 1);
  }

  [Fact]
  public async Task Rows_UploadGivenATagHere_ShowItOnTheRowAndTheTimeline()
  {
    Guid jobId = Guid.NewGuid();
    TagSummary finance = new(Guid.NewGuid(), "Finance", "blue", null, false);
    _api.Setup(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([finance], "t1"));
    _api.Setup(a => a.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadAccepted(jobId, Guid.NewGuid(), 1));
    _api.Setup(a => a.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Processing, null));
    await _upload.Choice.OpenTagPickerCommand.ExecuteAsync(null);
    await _upload.Choice.TagPicker.PickCommand.ExecuteAsync(finance);
    await _upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new InMemoryUploadSource("a.pdf", [0x25, 0x50, 0x44, 0x46]) });
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry("a.pdf", jobId: jobId), UploadTestData.Entry("other.pdf")));

    _viewModel.IsShown = true;
    await WaitUntilAsync(() => _viewModel.Rows.Count == 2);
    _viewModel.SelectedRow = _viewModel.Rows.Single(r => r.JobId == jobId);

    Assert.True(_viewModel.Rows.Single(r => r.JobId == jobId).HasGiven);
    Assert.False(_viewModel.Rows.Single(r => r.JobId != jobId).HasGiven);
    Assert.Equal("Finance", _viewModel.Timeline.Given?.Text);
    Assert.True(_viewModel.Timeline.HasGiven);
  }

  [Fact]
  public async Task Rows_ListedBeforeTheUploadWasAccepted_PickUpWhatItWasGivenOnTheNextRefresh()
  {
    Guid jobId = Guid.NewGuid();
    TagSummary finance = new(Guid.NewGuid(), "Finance", "blue", null, false);
    _api.Setup(a => a.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([finance], "t1"));
    _api.Setup(a => a.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadAccepted(jobId, Guid.NewGuid(), 1));
    _api.Setup(a => a.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Processing, null));
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry("a.pdf", jobId: jobId)));
    _viewModel.IsShown = true;
    await WaitUntilAsync(() => _viewModel.Rows.Count == 1);
    _viewModel.SelectedRow = _viewModel.Rows[0];
    Assert.False(_viewModel.Rows[0].HasGiven);
    await _upload.Choice.OpenTagPickerCommand.ExecuteAsync(null);
    await _upload.Choice.TagPicker.PickCommand.ExecuteAsync(finance);

    await _upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new InMemoryUploadSource("a.pdf", [0x25, 0x50, 0x44, 0x46]) });
    await WaitUntilAsync(() => _viewModel.Rows[0].HasGiven);

    Assert.Equal("Finance", _viewModel.Timeline.Given?.Text);
  }

  [Fact]
  public async Task LocalUploads_FilesWithoutAJob_ShowUntilTheyAreAccepted()
  {
    TaskCompletionSource<UploadAccepted> accepted = new();
    _api.Setup(a => a.UploadAsync(It.IsAny<Stream>(), "a.pdf", It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>())).Returns(accepted.Task);
    _api.Setup(a => a.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Processing, null));

    Task uploading = _upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[]
    {
      new InMemoryUploadSource("bad.xyz", [1]),
      new InMemoryUploadSource("a.pdf", [0x25, 0x50, 0x44, 0x46]),
    });
    await WaitUntilAsync(() => _viewModel.LocalUploads.Count == 2);
    Assert.True(_viewModel.HasLocalUploads);
    accepted.SetResult(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    await uploading;

    UploadItem refused = Assert.Single(_viewModel.LocalUploads);
    Assert.Equal(("bad.xyz", true), (refused.FileName, refused.IsFailed));
  }

  [Fact]
  public async Task Clear_AfterAList_ForgetsItAndStops()
  {
    Answer(UploadListFilter.All, UploadTestData.List(UploadTestData.Entry()));
    _viewModel.IsShown = true;
    await WaitUntilAsync(() => _viewModel.Rows.Count == 1);

    _viewModel.Clear();
    _time.Advance(ProcessingViewModel.IdleRefreshInterval * 2);
    await Task.Yield();

    Assert.Empty(_viewModel.Rows);
    Assert.Equal((false, 0, false), (_viewModel.IsShown, _viewModel.Counts.All, _viewModel.HasMore));
    Assert.Equal(1, ListCalls());
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new ProcessingViewModel(null!, _authentication.Object, _upload, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new ProcessingViewModel(_api.Object, null!, _upload, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new ProcessingViewModel(_api.Object, _authentication.Object, null!, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new ProcessingViewModel(_api.Object, _authentication.Object, _upload, null!)); // null! tests the guard.
  }

  public void Dispose()
  {
    _viewModel.Dispose();
    _upload.Dispose();
  }

  private void Answer(UploadListFilter filter, UploadList list) =>
    _api.Setup(a => a.ListUploadsAsync(filter, null, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(list);

  private int ListCalls() => _api.Invocations.Count(i => i.Method.Name == nameof(IScriniumApiClient.ListUploadsAsync));

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int i = 0; i < 10_000 && !condition(); i++)
    {
      await Task.Yield();
    }

    Assert.True(condition(), "The condition did not become true.");
  }
}