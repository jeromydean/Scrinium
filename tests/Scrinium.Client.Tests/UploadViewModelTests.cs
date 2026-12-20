using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public class UploadViewModelTests
{
  [Fact]
  public async Task PickAndUploadCommand_PickedFiles_UploadInOrder()
  {
    List<string> sent = [];
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((Stream _, string name, string type, CancellationToken _) => sent.Add($"{name} {type}"))
      .ReturnsAsync(Guid.NewGuid());
    Mock<IFilePicker> picker = Picker(Source("Invoice.pdf"), Source("scan.PNG"), Source("photo.jpeg"));
    UploadViewModel viewModel = new(apiClient.Object, picker.Object);

    await viewModel.PickAndUploadCommand.ExecuteAsync(null);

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
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((Stream content, string _, string _, CancellationToken _) =>
      {
        using (MemoryStream copy = new())
        {
          content.CopyTo(copy);
          received = copy.ToArray();
        }
      })
      .ReturnsAsync(Guid.NewGuid());
    UploadViewModel viewModel = new(apiClient.Object, Picker(new InMemoryUploadSource("a.pdf", [1, 2, 3])).Object);

    await viewModel.PickAndUploadCommand.ExecuteAsync(null);

    Assert.Equal([1, 2, 3], received);
  }

  [Fact]
  public async Task PickAndUploadCommand_PickerCancelled_UploadsNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object);

    await viewModel.PickAndUploadCommand.ExecuteAsync(null);

    Assert.Empty(viewModel.Uploads);
    Assert.False(viewModel.IsUploading);
    apiClient.Verify(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData("notes.docx", 10, "Scrinium accepts PDF, JPEG, PNG and TIFF files.")]
  [InlineData("empty.pdf", 0, "The file is empty.")]
  [InlineData("huge.tif", (50L * 1024 * 1024) + 1, "The file is larger than 50 MB.")]
  public async Task UploadFilesCommand_FileFailsTheCheck_IsFailedAndNeverSent(string name, long length, string expected)
  {
    Mock<IScriniumApiClient> apiClient = new();
    InMemoryUploadSource source = new(name, [1], length);
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object);

    await viewModel.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { source });

    UploadItem item = Assert.Single(viewModel.Uploads);
    Assert.Equal(UploadState.Failed, item.State);
    Assert.Equal(expected, item.Message);
    Assert.Equal(0, source.OpenCount);
    apiClient.Verify(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task UploadFilesCommand_ApiErrorOnOneFile_MarksOnlyThatFileAndUploadsTheNext()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "bad.pdf", It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("File size exceeds the limit of 50MB."));
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "good.pdf", It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(Guid.NewGuid());
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object);

    await viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("bad.pdf"), Source("good.pdf") });

    Assert.Collection(
      viewModel.Uploads,
      u => Assert.Equal((UploadState.Failed, "File size exceeds the limit of 50MB."), (u.State, u.Message)),
      u => Assert.Equal(UploadState.Done, u.State));
  }

  [Fact]
  public async Task UploadFilesCommand_FileCannotBeOpened_IsFailedAndTheNextStillUploads()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());
    InMemoryUploadSource locked = new("locked.pdf", [1]) { OpenFailure = new IOException("in use") };
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object);

    await viewModel.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { locked, Source("ok.png") });

    Assert.Collection(
      viewModel.Uploads,
      u => Assert.Equal((UploadState.Failed, "The file can't be read."), (u.State, u.Message)),
      u => Assert.Equal(UploadState.Done, u.State));
  }

  [Fact]
  public async Task UploadFilesCommand_SuccessfulFile_GoesWaitingUploadingDone()
  {
    TaskCompletionSource<Guid> first = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "one.pdf", It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(first.Task);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "two.pdf", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());
    UploadViewModel viewModel = new(apiClient.Object, Picker().Object);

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
    first.SetResult(Guid.NewGuid());
    await running;

    Assert.Equal(UploadState.Done, one.State);
    Assert.Equal([UploadState.Waiting, UploadState.Uploading, UploadState.Done], twoStates);
  }

  [Fact]
  public async Task IsUploading_DuringTheRun_IsTrueThenFalse()
  {
    TaskCompletionSource<Guid> pending = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(pending.Task);
    UploadViewModel viewModel = new(apiClient.Object, Picker(Source("a.pdf")).Object);
    Assert.False(viewModel.IsUploading);

    Task running = viewModel.PickAndUploadCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsUploading);
    pending.SetResult(Guid.NewGuid());
    await running;
    Assert.False(viewModel.IsUploading);
  }

  [Fact]
  public async Task UploadFilesCommand_DropWhilePickedFilesUpload_WaitsForThemInsteadOfRunningInParallel()
  {
    TaskCompletionSource<Guid> picked = new();
    List<string> started = [];
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Callback((Stream _, string name, string _, CancellationToken _) => started.Add(name))
      .Returns((Stream _, string name, string _, CancellationToken _) => name == "picked.pdf" ? picked.Task : Task.FromResult(Guid.NewGuid()));
    UploadViewModel viewModel = new(apiClient.Object, Picker(Source("picked.pdf")).Object);

    Task picking = viewModel.PickAndUploadCommand.ExecuteAsync(null);
    Task dropping = viewModel.UploadFilesCommand.ExecuteAsync(new[] { Source("dropped.png") });

    Assert.Equal(["picked.pdf"], started);
    Assert.Equal(UploadState.Waiting, viewModel.Uploads[1].State);
    Assert.True(viewModel.IsUploading);
    picked.SetResult(Guid.NewGuid());
    await Task.WhenAll(picking, dropping);
    Assert.Equal(["picked.pdf", "dropped.png"], started);
    Assert.All(viewModel.Uploads, u => Assert.Equal(UploadState.Done, u.State));
    Assert.False(viewModel.IsUploading);
  }

  [Fact]
  public async Task UploadFilesCommand_NullOrEmpty_DoesNothing()
  {
    UploadViewModel viewModel = new(new Mock<IScriniumApiClient>().Object, Picker().Object);

    await viewModel.UploadFilesCommand.ExecuteAsync(null);
    await viewModel.UploadFilesCommand.ExecuteAsync(Array.Empty<IUploadSource>());

    Assert.Empty(viewModel.Uploads);
    Assert.False(viewModel.IsUploading);
  }

  [Fact]
  public async Task PickAndUploadCommand_CancelledDuringAnUpload_MarksTheRestCancelled()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .Returns(async (Stream _, string _, string _, CancellationToken ct) =>
      {
        await Task.Delay(Timeout.Infinite, ct);
        return Guid.Empty;
      });
    UploadViewModel viewModel = new(apiClient.Object, Picker(Source("a.pdf"), Source("b.pdf")).Object);

    Task running = viewModel.PickAndUploadCommand.ExecuteAsync(null);
    viewModel.PickAndUploadCommand.Cancel();
    await running;

    Assert.All(viewModel.Uploads, u => Assert.Equal((UploadState.Failed, "Cancelled."), (u.State, u.Message)));
    Assert.False(viewModel.IsUploading);
  }

  [Theory]
  [InlineData(UploadState.Waiting, "Waiting")]
  [InlineData(UploadState.Uploading, "Uploading...")]
  [InlineData(UploadState.Done, "Done")]
  [InlineData(UploadState.Failed, "Failed")]
  public void Describe_State_ReturnsTheWord(UploadState state, string expected)
  {
    Assert.Equal(expected, UploadItem.Describe(state));
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new UploadViewModel(null!, Picker().Object)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new UploadViewModel(new Mock<IScriniumApiClient>().Object, null!)); // null! tests the guard.
  }

  [Fact]
  public void IsPaneOpen_NewViewModel_IsOpenAndCanBeCollapsed()
  {
    UploadViewModel viewModel = new(new Mock<IScriniumApiClient>().Object, new Mock<IFilePicker>().Object);
    Assert.True(viewModel.IsPaneOpen);

    viewModel.IsPaneOpen = false;

    Assert.False(viewModel.IsPaneOpen);
  }

  private static InMemoryUploadSource Source(string name) => new(name, [0x25, 0x50, 0x44, 0x46]);

  private static Mock<IFilePicker> Picker(params IUploadSource[] files)
  {
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(files);
    return picker;
  }
}