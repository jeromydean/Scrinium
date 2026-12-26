using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Planned;
using Scrinium.Client.Processing;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

// UI-20: the Processing screen, opened from the rail.
public sealed partial class MainWindowTests
{
  [AvaloniaFact]
  public async Task RailProcessing_Clicked_ShowsTheScreenOverTheHiddenDockAndEscapeGoesBack()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    AnswerUploads(apiClient, UploadEntryOf("Invoice.pdf", "application/pdf", UploadEntry.ReadyState, null, indexed: true));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Control dock = Find<Control>(window, "DocumentDock");
      Control processing = Find<Control>(window, "ProcessingArea");
      Assert.False(processing.IsVisible);

      Click(window, Find<Button>(window, "RailProcessing"));
      await WaitForAsync(() => Find<ListBox>(window, "UploadRows").ItemCount == 1);

      Assert.True(processing.IsVisible);
      Assert.False(dock.IsVisible);
      Assert.Same(window, TopLevel.GetTopLevel(dock));
      Assert.Contains("rail", Find<Button>(window, "RailProcessing").Classes);
      Assert.Contains("active", Find<Button>(window, "RailProcessing").Classes);
      Assert.DoesNotContain("active", Find<Button>(window, "RailSearch").Classes);
      List<string?> texts = TextsIn(Find<ListBox>(window, "UploadRows"));
      Assert.Contains("Invoice.pdf", texts);
      Assert.Contains("You", texts);
      Assert.Contains(UploadText.Searchable, texts);
      Assert.Equal("All  1", Find<Button>(window, "TabAll").Content);

      window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      Dispatcher.UIThread.RunJobs();

      Assert.False(processing.IsVisible);
      Assert.True(dock.IsVisible);
      Assert.Contains("active", Find<Button>(window, "RailSearch").Classes);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RailProcessingBadge_UploadsInProgress_ShowsTheirCount()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    AnswerUploads(apiClient, new UploadCounts(5, 3, 0, 2), UploadEntryOf("a.pdf", "application/pdf", UploadEntry.ProcessingState, "OCR"));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Border badge = Find<Border>(window, "RailProcessingBadge");
      Assert.False(badge.IsVisible);

      Click(window, Find<Button>(window, "RailProcessing"));
      await WaitForAsync(() => badge.IsVisible);

      Assert.Equal("3", ((TextBlock)badge.Child!).Text); // ! : the badge's template always has its text block.
      Assert.Equal("In progress  3", Find<Button>(window, "TabInProgress").Content);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ProcessingScreen_UploadInProgress_ShowsItsStagesProgressAndTimeline()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    UploadEntry entry = UploadEntryOf("site-survey.tiff", "image/tiff", UploadEntry.ProcessingState, "OCR") with { Progress = new UploadProgress(14, 38), PageCount = 38 };
    AnswerUploads(apiClient, entry);
    apiClient.Setup(c => c.GetUploadAsync(entry.JobId, It.IsAny<CancellationToken>())).ReturnsAsync(new UploadDetails(entry,
    [
      new UploadEvent(entry.UploadedAt, UploadEvent.ReceivedKind, "Received", null),
      new UploadEvent(entry.UploadedAt.AddSeconds(7), UploadEvent.StageFinishedKind, "Split", "38 pages"),
      new UploadEvent(entry.UploadedAt.AddSeconds(8), UploadEvent.StageFinishedKind, "Text", "No text layer"),
    ]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<Button>(window, "RailProcessing"));
      ListBox rows = Find<ListBox>(window, "UploadRows");
      await WaitForAsync(() => rows.ItemCount == 1);

      List<string?> texts = TextsIn(rows);
      Assert.Contains("OCR 14/38", texts);
      Assert.Contains("Reading text (OCR)", texts);
      Assert.Contains("Indexed", texts);

      Click(window, rows.ContainerFromIndex(0)!); // ! : the row was just counted.
      await WaitForAsync(() => viewModel.Processing.Timeline.HasUpload);

      Assert.Equal("site-survey.tiff", Find<TextBlock>(window, "TimelineTitle").Text);
      Assert.True(Find<ProgressBar>(window, "TimelineProgress").IsVisible);
      List<string?> timeline = TextsIn(Find<ItemsControl>(window, "TimelineEntries"));
      Assert.Contains(UploadText.Received, timeline);
      Assert.Contains("Split: 38 pages", timeline);
      Assert.Contains("OCR: 14 of 38 pages", timeline);
      Assert.Contains("Attach", timeline);
      Assert.Contains(UploadText.Searchable, timeline);
      Assert.False(Find<Button>(window, "TimelineOpenButton").IsVisible);
      ViewCapture.SavePng(window, "processing-in-progress");
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RetryButton_Clicked_RetriesTheUploadAndShowsItRestarted()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    UploadEntry failed = UploadEntryOf("scan.pdf", "application/pdf", UploadEntry.FailedState, "Split") with { Error = "The PDF is damaged.", CanRetry = true };
    UploadEntry restarted = failed with { State = UploadEntry.ProcessingState, Error = null, CanRetry = false };
    UploadList before = new([failed], null, new UploadCounts(1, 0, 1, 1));
    UploadList after = new([restarted], null, new UploadCounts(1, 1, 0, 1));
    bool retried = false;
    apiClient.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => retried ? after : before);
    apiClient.Setup(c => c.RetryUploadAsync(failed.JobId, It.IsAny<CancellationToken>())).ReturnsAsync(() =>
    {
      retried = true;
      return restarted;
    });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<Button>(window, "RailProcessing"));
      ListBox rows = Find<ListBox>(window, "UploadRows");
      await WaitForAsync(() => rows.ItemCount == 1);
      Assert.Contains("The PDF is damaged.", TextsIn(rows));
      Button retry = rows.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "UploadRetryButton");
      Assert.True(retry.IsVisible);

      Click(window, retry);
      await WaitForAsync(() => viewModel.Processing.Rows[0].IsProcessing);

      apiClient.Verify(c => c.RetryUploadAsync(failed.JobId, It.IsAny<CancellationToken>()), Times.Once);
      Assert.False(retry.IsVisible);
      Assert.Contains("Splitting into pages", TextsIn(rows));
      Assert.Equal("Failed  0", Find<Button>(window, "TabFailed").Content);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TabFailed_Clicked_ListsTheFailedUploads()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    AnswerUploads(apiClient, UploadEntryOf("a.pdf", "application/pdf", UploadEntry.ReadyState, null, indexed: true));
    UploadEntry failed = UploadEntryOf("b.pdf", "application/pdf", UploadEntry.FailedState, "Split") with { Error = "The PDF is damaged." };
    apiClient.Setup(c => c.ListUploadsAsync(UploadListFilter.Failed, It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList([failed], null, new UploadCounts(2, 0, 1, 2)));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<Button>(window, "RailProcessing"));
      await WaitForAsync(() => viewModel.Processing.Rows.Count == 1);

      Click(window, Find<Button>(window, "TabFailed"));
      await WaitForAsync(() => viewModel.Processing.Rows.Count == 1 && viewModel.Processing.Rows[0].FileName == "b.pdf");

      Assert.Contains("selected", Find<Button>(window, "TabFailed").Classes);
      Assert.DoesNotContain("selected", Find<Button>(window, "TabAll").Classes);
      Assert.Contains("The PDF is damaged.", TextsIn(Find<ListBox>(window, "UploadRows")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task UploadButton_Clicked_ShowsRefusedFilesWithTheirReasonAboveTheList()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    Guid jobId = Guid.NewGuid();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "Invoice.pdf", "application/pdf", It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadAccepted(jobId, Guid.NewGuid(), 1));
    apiClient.Setup(c => c.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Ready, null));
    AnswerUploads(apiClient, UploadEntryOf("Invoice.pdf", "application/pdf", UploadEntry.ReadyState, null, indexed: true) with { JobId = jobId });
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([UploadSource("Invoice.pdf"), UploadSource("notes.xyz")]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<Button>(window, "RailProcessing"));

      Click(window, Find<Button>(window, "DropZone"));
      await WaitForAsync(() => viewModel.Upload.Uploads.Count == 2 && !viewModel.Upload.IsUploading && viewModel.Processing.Rows.Count == 1);

      List<string?> local = TextsIn(Find<ItemsControl>(window, "LocalUploads"));
      Assert.Contains("notes.xyz", local);
      Assert.Contains("Failed", local);
      Assert.Contains("Scrinium accepts PDF, JPEG, PNG, TIFF, DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP files.", local);
      Assert.DoesNotContain("Invoice.pdf", local);
      Assert.Contains("Invoice.pdf", TextsIn(Find<ListBox>(window, "UploadRows")));
      picker.Verify(p => p.PickFilesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task TimelineOpenButton_Clicked_OpensTheDocumentInTheDock()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearches(apiClient, total: 0, count: 0);
    UploadEntry ready = UploadEntryOf("Invoice.pdf", "application/pdf", UploadEntry.ReadyState, null, indexed: true) with { BundleId = bundleId, DocumentNumber = 10423 };
    AnswerUploads(apiClient, ready);
    apiClient.Setup(c => c.GetUploadAsync(ready.JobId, It.IsAny<CancellationToken>())).ReturnsAsync(new UploadDetails(ready, []));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<Button>(window, "RailProcessing"));
      ListBox rows = Find<ListBox>(window, "UploadRows");
      await WaitForAsync(() => rows.ItemCount == 1);
      Click(window, rows.ContainerFromIndex(0)!); // ! : the row was just counted.
      await WaitForAsync(() => viewModel.Processing.Timeline.CanOpen);

      Click(window, Find<Button>(window, "TimelineOpenButton"));
      await WaitForAsync(() => viewModel.Documents.ActiveDocument is not null);

      Assert.True(viewModel.IsDockShown);
      Assert.Equal(bundleId, viewModel.Documents.ActiveDocument?.BundleId);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ActiveUploadsButton_Clicked_ShowsTheProcessingScreen()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    AnswerUploads(apiClient);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>())).Returns(new TaskCompletionSource<UploadAccepted>().Task);
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([UploadSource("a.pdf")]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<Button>(window, "UploadButton"));
      await WaitForAsync(() => Find<Button>(window, "ActiveUploadsButton").IsVisible);

      Click(window, Find<Button>(window, "ActiveUploadsButton"));

      Assert.True(viewModel.IsProcessingShown);
      Assert.Contains("a.pdf", TextsIn(Find<ItemsControl>(window, "LocalUploads")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("UploadFolderButton", nameof(PlannedFeatures.UploadFolder))]
  [InlineData("ImportSourcesButton", nameof(PlannedFeatures.ImportSources))]
  [InlineData("UploadDefaultsTag", nameof(PlannedFeatures.UploadDefaults))]
  [InlineData("PlannedAppliedAtUpload", nameof(PlannedFeatures.AppliedAtUpload))]
  public async Task PlannedProcessingPart_ScreenShown_IsDisabledWithItsToolTipAndName(string name, string feature)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    AnswerUploads(apiClient);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<Button>(window, "RailProcessing"));

      AssertPlanned(Find<Control>(window, name), Feature(feature));
    }
    finally
    {
      window.Close();
    }
  }

  private static void AnswerUploads(Mock<IScriniumApiClient> apiClient, params UploadEntry[] entries) =>
    AnswerUploads(apiClient, new UploadCounts(entries.Length, entries.Count(e => e.State == UploadEntry.ProcessingState), entries.Count(e => e.State == UploadEntry.FailedState), entries.Length), entries);

  private static void AnswerUploads(Mock<IScriniumApiClient> apiClient, UploadCounts counts, params UploadEntry[] entries)
  {
    apiClient.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList(entries, null, counts));
    foreach (UploadEntry entry in entries)
    {
      apiClient.Setup(c => c.GetUploadAsync(entry.JobId, It.IsAny<CancellationToken>())).ReturnsAsync(new UploadDetails(entry, []));
    }
  }

  // An upload of the user's; stages as the API would show them for a file that needs no conversion.
  private static UploadEntry UploadEntryOf(string fileName, string contentType, string state, string? stage, bool indexed = false)
  {
    string[] names = ["Received", "Split", "Text", "Barcodes", "OCR", "Attach", "Indexed"];
    int at = stage is null ? names.Length : Array.IndexOf(names, stage);
    List<UploadStage> stages = names.Select((n, i) => new UploadStage(n, StageState(i, at, state, indexed))).ToList();
    return new UploadEntry(
      Guid.NewGuid(), Guid.NewGuid(), 1, fileName, contentType, 2_400_000, null, false,
      new DateTimeOffset(2026, 12, 22, 14, 6, 2, TimeSpan.Zero), UploadEntry.You, state, stage, stages, null, null, indexed, false);
  }

  private static string StageState(int index, int at, string state, bool indexed)
  {
    if (state == UploadEntry.ReadyState)
    {
      return index < 6 || indexed ? "done" : "active";
    }

    if (index < at)
    {
      return "done";
    }

    if (index == at)
    {
      return state == UploadEntry.FailedState ? "failed" : "active";
    }

    return "pending";
  }
}