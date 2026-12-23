using System.Net;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public class UploadViewModelTests
{
  private readonly FakeTimeProvider _time = new();

  [Fact]
  public async Task PickAndUploadCommand_PickedFiles_UploadInOrder()
  {
    List<string> sent = [];
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Callback((Stream _, string name, string type, UploadChoice _, CancellationToken _) => sent.Add($"{name} {type}"))
      .ReturnsAsync(Accepted());
    Mock<IFilePicker> picker = Picker(Source("Invoice.pdf"), Source("scan.PNG"), Source("photo.jpeg"));
    UploadViewModel viewModel = new(apiClient.Object, picker.Object, _time, NoChoice(apiClient.Object));

    await viewModel.PickAndUploadCommand.ExecuteAsync(null);
    PollOnce();

    Assert.Equal(["Invoice.pdf application/pdf", "scan.PNG image/png", "photo.jpeg image/jpeg"], sent);
    Assert.Equal(["Invoice.pdf", "scan.PNG", "photo.jpeg"], viewModel.Uploads.Select(u => u.FileName));
    Assert.All(viewModel.Uploads, u =>
    {
      Assert.Equal(UploadState.Done, u.State);
      Assert.Equal("Uploaded. It appears in search once it has been indexed.", u.Message);
    });
  }

  [Fact]
  public async Task PickAndUploadCommand_File_SendsItsBytes()
  {
    byte[]? received = null;
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Callback((Stream content, string _, string _, UploadChoice _, CancellationToken _) =>
      {
        using (MemoryStream copy = new())
        {
          content.CopyTo(copy);
          received = copy.ToArray();
        }
      })
      .ReturnsAsync(Accepted());
    UploadViewModel viewModel = new(apiClient.Object, Picker(new InMemoryUploadSource("a.pdf", [1, 2, 3])).Object, _time, NoChoice(apiClient.Object));

    await viewModel.PickAndUploadCommand.ExecuteAsync(null);

    Assert.Equal([1, 2, 3], received);
  }

  [Fact]
  public async Task PickAndUploadCommand_PickerCancelled_UploadsNothing()
  {
    Mock<IScriniumApiClient> apiClient = ApiClient();
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.PickAndUploadCommand.ExecuteAsync(null);

    Assert.Empty(viewModel.Uploads);
    Assert.False(viewModel.IsUploading);
    apiClient.Verify(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData("notes.xyz", 10, "Scrinium accepts PDF, JPEG, PNG, TIFF, DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP files.")]
  [InlineData("empty.pdf", 0, "The file is empty.")]
  [InlineData("huge.tif", (50L * 1024 * 1024) + 1, "The file is larger than 50 MB.")]
  public async Task UploadFilesCommand_FileFailsTheCheck_IsFailedAndNeverSent(string name, long length, string expected)
  {
    Mock<IScriniumApiClient> apiClient = ApiClient();
    InMemoryUploadSource source = new(name, [1], length);
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { source });

    UploadItem item = Assert.Single(viewModel.Uploads);
    Assert.Equal(UploadState.Failed, item.State);
    Assert.Equal(expected, item.Message);
    Assert.Equal(0, source.OpenCount);
    apiClient.Verify(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task UploadFilesCommand_ApiErrorOnOneFile_MarksOnlyThatFileAndUploadsTheNext()
  {
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "bad.pdf", It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("File size exceeds the limit of 50MB."));
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "good.pdf", It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Accepted());
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("bad.pdf"), Source("good.pdf") });
    PollOnce();

    Assert.Collection(
      viewModel.Uploads,
      u => Assert.Equal((UploadState.Failed, "File size exceeds the limit of 50MB."), (u.State, u.Message)),
      u => Assert.Equal(UploadState.Done, u.State));
  }

  [Fact]
  public async Task UploadFilesCommand_FileCannotBeOpened_IsFailedAndTheNextStillUploads()
  {
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>())).ReturnsAsync(Accepted());
    InMemoryUploadSource locked = new("locked.pdf", [1]) { OpenFailure = new IOException("in use") };
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { locked, Source("ok.png") });
    PollOnce();

    Assert.Collection(
      viewModel.Uploads,
      u => Assert.Equal((UploadState.Failed, "The file can't be read."), (u.State, u.Message)),
      u => Assert.Equal(UploadState.Done, u.State));
  }

  [Fact]
  public async Task UploadFilesCommand_SuccessfulFile_GoesWaitingUploadingProcessingDone()
  {
    TaskCompletionSource<UploadAccepted> first = new();
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "one.pdf", It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>())).Returns(first.Task);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "two.pdf", It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>())).ReturnsAsync(Accepted());
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    Task running = viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("one.pdf"), Source("two.pdf") });
    UploadItem one = viewModel.Uploads[0];
    UploadItem two = viewModel.Uploads[1];
    List<UploadState> twoStates = [two.State];
    two.PropertyChanged += (_, e) =>
    {
      if (e.PropertyName == nameof(UploadItem.State))
      {
        twoStates.Add(two.State);
      }
    };

    Assert.Equal(UploadState.Uploading, one.State);
    Assert.Equal("Uploading...", one.StateText);
    Assert.Null(one.Message);
    Assert.Equal(UploadState.Waiting, two.State);
    first.SetResult(Accepted());
    await running;
    PollOnce();

    Assert.Equal(UploadState.Done, one.State);
    Assert.Equal([UploadState.Waiting, UploadState.Uploading, UploadState.Processing, UploadState.Done], twoStates);
  }

  [Fact]
  public async Task IsUploading_DuringTheRun_IsTrueThenFalse()
  {
    TaskCompletionSource<UploadAccepted> pending = new();
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>())).Returns(pending.Task);
    UploadViewModel viewModel = new(apiClient.Object, Picker(Source("a.pdf")).Object, _time, NoChoice(apiClient.Object));
    Assert.False(viewModel.IsUploading);

    Task running = viewModel.PickAndUploadCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsUploading);
    pending.SetResult(Accepted());
    await running;
    Assert.False(viewModel.IsUploading);
  }

  [Fact]
  public async Task UploadFilesCommand_DropWhilePickedFilesUpload_WaitsForThemInsteadOfRunningInParallel()
  {
    TaskCompletionSource<UploadAccepted> picked = new();
    List<string> started = [];
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Callback((Stream _, string name, string _, UploadChoice _, CancellationToken _) => started.Add(name))
      .Returns((Stream _, string name, string _, UploadChoice _, CancellationToken _) => name == "picked.pdf" ? picked.Task : Task.FromResult(Accepted()));
    UploadViewModel viewModel = new(apiClient.Object, Picker(Source("picked.pdf")).Object, _time, NoChoice(apiClient.Object));

    Task picking = viewModel.PickAndUploadCommand.ExecuteAsync(null);
    Task dropping = viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("dropped.png") });

    Assert.Equal(["picked.pdf"], started);
    Assert.Equal(UploadState.Waiting, viewModel.Uploads[1].State);
    Assert.True(viewModel.IsUploading);
    picked.SetResult(Accepted());
    await Task.WhenAll(picking, dropping);
    PollOnce();
    Assert.Equal(["picked.pdf", "dropped.png"], started);
    Assert.All(viewModel.Uploads, u => Assert.Equal(UploadState.Done, u.State));
    Assert.False(viewModel.IsUploading);
  }

  [Fact]
  public async Task UploadFilesCommand_NullOrEmpty_DoesNothing()
  {
    UploadViewModel viewModel = new(new Mock<IScriniumApiClient>().Object, Picker().Object, _time, NoChoice());

    await viewModel.UploadFilesCommand.ExecuteAsync(null);
    await viewModel.UploadFilesCommand.ExecuteAsync(Array.Empty<IUploadSource>());

    Assert.Empty(viewModel.Uploads);
    Assert.False(viewModel.IsUploading);
  }

  [Fact]
  public async Task PickAndUploadCommand_CancelledDuringAnUpload_MarksTheRestCancelled()
  {
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Returns(async (Stream _, string _, string _, UploadChoice _, CancellationToken ct) =>
      {
        await Task.Delay(Timeout.Infinite, ct);
        return Accepted();
      });
    UploadViewModel viewModel = new(apiClient.Object, Picker(Source("a.pdf"), Source("b.pdf")).Object, _time, NoChoice(apiClient.Object));

    Task running = viewModel.PickAndUploadCommand.ExecuteAsync(null);
    viewModel.PickAndUploadCommand.Cancel();
    await running;

    Assert.All(viewModel.Uploads, u => Assert.Equal((UploadState.Failed, "Cancelled."), (u.State, u.Message)));
    Assert.False(viewModel.IsUploading);
  }

  [Theory]
  [InlineData(UploadState.Waiting, "Waiting")]
  [InlineData(UploadState.Uploading, "Uploading...")]
  [InlineData(UploadState.Processing, "Processing...")]
  [InlineData(UploadState.Done, "Done")]
  [InlineData(UploadState.Failed, "Failed")]
  public void Describe_State_ReturnsTheWord(UploadState state, string expected)
  {
    Assert.Equal(expected, UploadItem.Describe(state));
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new UploadViewModel(null!, Picker().Object, _time, NoChoice())); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new UploadViewModel(new Mock<IScriniumApiClient>().Object, null!, _time, NoChoice())); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new UploadViewModel(new Mock<IScriniumApiClient>().Object, Picker().Object, null!, NoChoice())); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new UploadViewModel(new Mock<IScriniumApiClient>().Object, Picker().Object, _time, null!)); // null! tests the guard.
  }

  [Fact]
  public async Task UploadFilesCommand_StripSet_SendsTheTypeAndTagsWithEveryFileAndRemembersThemByJob()
  {
    Guid jobId = Guid.NewGuid();
    List<UploadChoice> sent = [];
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Callback((Stream _, string _, string _, UploadChoice choice, CancellationToken _) => sent.Add(choice))
      .ReturnsAsync(Accepted(jobId));
    UploadChoiceViewModel choice = await ChoiceWithInvoiceAndFinanceAsync(apiClient);
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, choice);

    await viewModel.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { Source("a.pdf"), Source("b.pdf") });

    Assert.Equal(2, sent.Count);
    Assert.All(sent, c =>
    {
      Assert.Equal(InvoiceType.Id, c.DocumentTypeId);
      Assert.Equal([FinanceTag.Id], c.TagIds);
    });
    Assert.All(viewModel.Uploads, u => Assert.Equal("Invoice \u00B7 Finance", u.Given.Text));
    Assert.Equal("Invoice \u00B7 Finance", viewModel.GivenFor(jobId)?.Text);
    Assert.True(choice.HasChoice);
  }

  [Fact]
  public async Task PickAndUploadCommand_StripSet_SendsTheChoiceWithPickedFilesToo()
  {
    UploadChoice? sent = null;
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Callback((Stream _, string _, string _, UploadChoice choice, CancellationToken _) => sent = choice)
      .ReturnsAsync(Accepted());
    UploadViewModel viewModel = new(apiClient.Object, Picker(Source("picked.pdf")).Object, _time, await ChoiceWithInvoiceAndFinanceAsync(apiClient));

    await viewModel.PickAndUploadCommand.ExecuteAsync(null);

    Assert.Equal(InvoiceType.Id, sent?.DocumentTypeId);
  }

  [Fact]
  public async Task UploadFilesCommand_StripClearedAfterwards_EarlierUploadsKeepWhatTheyWereGiven()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    UploadChoiceViewModel choice = await ChoiceWithInvoiceAndFinanceAsync(apiClient);
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, choice);
    await viewModel.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { Source("a.pdf") });

    choice.ClearCommand.Execute(null);

    Assert.False(choice.HasChoice);
    Assert.Equal("Invoice \u00B7 Finance", viewModel.Uploads[0].Given.Text);
    Assert.Equal("Invoice \u00B7 Finance", viewModel.GivenFor(jobId)?.Text);
  }

  [Fact]
  public async Task UploadFilesCommand_NoChoice_SendsNoneAndRemembersNothing()
  {
    Guid jobId = Guid.NewGuid();
    UploadChoice? sent = null;
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .Callback((Stream _, string _, string _, UploadChoice choice, CancellationToken _) => sent = choice)
      .ReturnsAsync(Accepted(jobId));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { Source("a.pdf") });

    Assert.Null(sent?.DocumentTypeId);
    Assert.Empty(sent?.TagIds ?? [Guid.Empty]);
    Assert.Null(viewModel.GivenFor(jobId));
  }

  [Fact]
  public async Task UploadFilesCommand_Accepted_IsProcessingUntilTheServerIsReady()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    AnswerStatuses(apiClient, jobId, Status(UploadProcessingState.Processing), Status(UploadProcessingState.Ready));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    UploadItem item = Assert.Single(viewModel.Uploads);

    Assert.Equal(UploadState.Processing, item.State);
    Assert.True(item.IsActive);
    Assert.Null(item.Message);
    Assert.False(viewModel.IsUploading);
    PollOnce();
    Assert.Equal(UploadState.Processing, item.State);
    PollOnce();
    Assert.Equal((UploadState.Done, UploadViewModel.UploadedMessage), (item.State, item.Message));
    apiClient.Verify(c => c.GetUploadStatusAsync(jobId, It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task UploadFilesCommand_Accepted_RaisesAcceptedWithTheJobIdThenFinishedOnceReady()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    AnswerStatuses(apiClient, jobId, Status(UploadProcessingState.Processing), Status(UploadProcessingState.Ready));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));
    List<string> raised = [];
    viewModel.Accepted += (_, item) => raised.Add($"accepted {item.FileName} {item.JobId}");
    viewModel.Finished += (_, item) => raised.Add($"finished {item.FileName} {item.State}");

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    PollOnce();
    PollOnce();

    Assert.Equal([$"accepted a.pdf {jobId}", "finished a.pdf Done"], raised);
  }

  [Fact]
  public async Task UploadFilesCommand_ProcessingFails_RaisesFinished()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    AnswerStatuses(apiClient, jobId, new UploadStatus(UploadProcessingState.Failed, null));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));
    List<UploadState> finished = [];
    viewModel.Finished += (_, item) => finished.Add(item.State);

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    PollOnce();

    Assert.Equal([UploadState.Failed], finished);
  }

  [Fact]
  public async Task UploadFilesCommand_RejectedByTheApi_RaisesNeitherEvent()
  {
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("File size exceeds the limit of 50MB."));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));
    int raised = 0;
    viewModel.Accepted += (_, _) => raised++;
    viewModel.Finished += (_, _) => raised++;

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    PollOnce();

    Assert.Equal(0, raised);
    Assert.Null(Assert.Single(viewModel.Uploads).JobId);
  }

  [Theory]
  [InlineData("The file has no pages.", "The file has no pages.")]
  [InlineData(null, UploadViewModel.ProcessingFailedMessage)]
  public async Task UploadFilesCommand_ProcessingFails_IsFailedWithTheServerError(string? error, string expected)
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    AnswerStatuses(apiClient, jobId, Status(UploadProcessingState.Processing), new UploadStatus(UploadProcessingState.Failed, error));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    PollOnce();
    PollOnce();

    UploadItem item = Assert.Single(viewModel.Uploads);
    Assert.Equal((UploadState.Failed, expected), (item.State, item.Message));
  }

  [Fact]
  public async Task UploadFilesCommand_StillProcessing_PollsEverySecondForTenSecondsThenEveryFiveSeconds()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    AnswerStatuses(apiClient, jobId, Status(UploadProcessingState.Processing));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    AdvanceSeconds(10);
    int afterTenSeconds = StatusCalls(apiClient, jobId);
    AdvanceSeconds(4);
    int afterFourteenSeconds = StatusCalls(apiClient, jobId);
    AdvanceSeconds(1);
    int afterFifteenSeconds = StatusCalls(apiClient, jobId);

    Assert.Equal(10, afterTenSeconds);
    Assert.Equal(10, afterFourteenSeconds);
    Assert.Equal(11, afterFifteenSeconds);
    Assert.Equal(UploadState.Processing, viewModel.Uploads[0].State);
  }

  [Theory]
  [InlineData(HttpStatusCode.InternalServerError)]
  [InlineData(HttpStatusCode.Unauthorized)]
  [InlineData(null)]
  public async Task UploadFilesCommand_TransientErrorWhilePolling_KeepsPolling(HttpStatusCode? statusCode)
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    apiClient.SetupSequence(c => c.GetUploadStatusAsync(jobId, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached.", statusCode))
      .ReturnsAsync(Status(UploadProcessingState.Ready));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    PollOnce();
    Assert.Equal(UploadState.Processing, viewModel.Uploads[0].State);
    PollOnce();

    Assert.Equal(UploadState.Done, viewModel.Uploads[0].State);
  }

  [Fact]
  public async Task UploadFilesCommand_UploadNotFoundWhilePolling_IsFailedAsNoLongerAvailable()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    apiClient.Setup(c => c.GetUploadStatusAsync(jobId, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("Not found.", HttpStatusCode.NotFound));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    PollOnce();
    PollOnce();

    UploadItem item = viewModel.Uploads[0];
    Assert.Equal((UploadState.Failed, "The upload is no longer available."), (item.State, item.Message));
    apiClient.Verify(c => c.GetUploadStatusAsync(jobId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task StopPolling_WhileProcessing_StopsAskingAndShowsTheFileAsUploaded()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    AnswerStatuses(apiClient, jobId, Status(UploadProcessingState.Processing));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));
    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    PollOnce();

    viewModel.StopPolling();
    await WaitUntilAsync(() => viewModel.Uploads[0].State != UploadState.Processing);
    _time.Advance(TimeSpan.FromMinutes(1));

    UploadItem item = viewModel.Uploads[0];
    Assert.Equal((UploadState.Done, UploadViewModel.PollingStoppedMessage), (item.State, item.Message));
    apiClient.Verify(c => c.GetUploadStatusAsync(jobId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task StopPolling_ThenANewUpload_PollsTheNewUpload()
  {
    Mock<IScriniumApiClient> apiClient = ApiClient();
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));
    viewModel.StopPolling();

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });
    PollOnce();

    Assert.Equal((UploadState.Done, UploadViewModel.UploadedMessage), (viewModel.Uploads[0].State, viewModel.Uploads[0].Message));
  }

  [Fact]
  public async Task Dispose_WhileProcessing_StopsPolling()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = ApiClient(jobId);
    AnswerStatuses(apiClient, jobId, Status(UploadProcessingState.Processing));
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));
    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("a.pdf") });

    viewModel.Dispose();
    await WaitUntilAsync(() => viewModel.Uploads[0].State != UploadState.Processing);
    _time.Advance(TimeSpan.FromMinutes(1));

    apiClient.Verify(c => c.GetUploadStatusAsync(jobId, It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public void ActiveCount_NewViewModel_IsZeroAndHidden()
  {
    UploadViewModel viewModel = new(ApiClient().Object, Picker().Object, _time, NoChoice(ApiClient().Object));

    Assert.Equal(0, viewModel.ActiveCount);
    Assert.False(viewModel.HasActiveUploads);
  }

  [Fact]
  public async Task ActiveCount_FilesWaitingUploadingAndProcessing_CountsThemUntilDone()
  {
    TaskCompletionSource<UploadAccepted> first = new();
    Mock<IScriniumApiClient> apiClient = ApiClient();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "one.pdf", It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>())).Returns(first.Task);
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object, _time, NoChoice(apiClient.Object));
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    Task running = viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("one.pdf"), Source("two.pdf") });

    Assert.Equal(2, viewModel.ActiveCount);
    Assert.True(viewModel.HasActiveUploads);
    Assert.Equal("2 uploading", viewModel.ActiveText);
    first.SetResult(Accepted());
    await running;
    Assert.Equal(2, viewModel.ActiveCount);
    PollOnce();
    Assert.Equal(0, viewModel.ActiveCount);
    Assert.False(viewModel.HasActiveUploads);
    Assert.Contains(nameof(UploadViewModel.ActiveText), changed);
  }

  [Fact]
  public async Task ActiveCount_FileFailsTheCheck_IsNotCounted()
  {
    UploadViewModel viewModel = new(ApiClient().Object, Picker().Object, _time, NoChoice(ApiClient().Object));

    await viewModel.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new InMemoryUploadSource("empty.pdf", [1], 0) });

    Assert.Equal(UploadState.Failed, Assert.Single(viewModel.Uploads).State);
    Assert.Equal(0, viewModel.ActiveCount);
    Assert.False(viewModel.HasActiveUploads);
  }

  // Fires the first poll (or any 1-second poll in the first 10 seconds).
  private void PollOnce() => _time.Advance(UploadViewModel.FastPollInterval);

  // One second at a time: FakeTimeProvider jumps straight to the end of one Advance, so a delay
  // started by a timer that fired during it would not fire within it.
  private void AdvanceSeconds(int seconds)
  {
    for (int i = 0; i < seconds; i++)
    {
      _time.Advance(TimeSpan.FromSeconds(1));
    }
  }

  // A cancelled delay finishes on the thread pool; wait for its continuation without a real clock.
  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int i = 0; i < 10_000 && !condition(); i++)
    {
      await Task.Yield();
    }

    Assert.True(condition(), "The condition did not become true.");
  }

  private static UploadAccepted Accepted(Guid? jobId = null) => new(jobId ?? Guid.NewGuid(), Guid.NewGuid(), 10423);

  private static UploadStatus Status(UploadProcessingState state) => new(state, null);

  private static readonly DocumentTypeSummary InvoiceType = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000b2"), "Invoice", null, false);
  private static readonly TagSummary FinanceTag = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "blue", null, false);

  private static UploadChoiceViewModel NoChoice(IScriniumApiClient? apiClient = null)
  {
    IScriniumApiClient client = apiClient ?? new Mock<IScriniumApiClient>().Object;
    return new UploadChoiceViewModel(client, new MetadataLists(client, TimeProvider.System));
  }

  // A strip set to the type Invoice and the tag Finance, chosen through its pickers.
  private static async Task<UploadChoiceViewModel> ChoiceWithInvoiceAndFinanceAsync(Mock<IScriniumApiClient> apiClient)
  {
    apiClient.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([FinanceTag], "t1"));
    apiClient.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([InvoiceType], "d1"));
    UploadChoiceViewModel choice = NoChoice(apiClient.Object);
    await choice.OpenTypePickerCommand.ExecuteAsync(null);
    choice.ChooseTypeCommand.Execute(choice.TypeChoices.Single(t => t.Id == InvoiceType.Id));
    await choice.OpenTagPickerCommand.ExecuteAsync(null);
    await choice.TagPicker.PickCommand.ExecuteAsync(FinanceTag);
    return choice;
  }

  // An API client whose uploads are accepted (as jobId when given) and whose status calls answer Ready.
  private static Mock<IScriniumApiClient> ApiClient(Guid? jobId = null)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => Accepted(jobId));

    apiClient.Setup(c => c.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Status(UploadProcessingState.Ready));
    return apiClient;
  }

  // Each status call answers the next status; the last one repeats.
  private static void AnswerStatuses(Mock<IScriniumApiClient> apiClient, Guid jobId, params UploadStatus[] statuses)
  {
    int call = 0;
    apiClient.Setup(c => c.GetUploadStatusAsync(jobId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => statuses[Math.Min(call++, statuses.Length - 1)]);
  }

  private static int StatusCalls(Mock<IScriniumApiClient> apiClient, Guid jobId) =>
    apiClient.Invocations.Count(i => i.Method.Name == nameof(IScriniumApiClient.GetUploadStatusAsync) && Equals(i.Arguments[0], jobId));

  private static InMemoryUploadSource Source(string name) => new(name, [0x25, 0x50, 0x44, 0x46]);

  private static Mock<IFilePicker> Picker(params IUploadSource[] files)
  {
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(files);
    return picker;
  }
}