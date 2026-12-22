using System.Buffers.Text;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

public sealed partial class MainWindowTests
{
  private static readonly IOptions<ScriniumClientOptions> ClientOptions =
    Options.Create(new ScriniumClientOptions { ApiBaseUrl = new Uri("http://api.test/") });

  [AvaloniaTheory]
  [InlineData(ApiStatus.Reachable, "API reachable at http://api.test/.")]
  [InlineData(ApiStatus.SignInRequired, "API reachable at http://api.test/ (sign-in required).")]
  [InlineData(ApiStatus.Error, "The API at http://api.test/ answered with an error.")]
  [InlineData(ApiStatus.Unreachable, "The API at http://api.test/ cannot be reached. Is it running?")]
  public async Task StatusText_CheckFinished_ShowsTheStatusSentence(ApiStatus status, string expected)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      await viewModel.CheckApiCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(expected, Find<TextBlock>(window, "StatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CheckAgainButton_Clicked_ChecksTheApiAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Unreachable)
      .ReturnsAsync(ApiStatus.SignInRequired);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      await viewModel.CheckApiCommand.ExecuteAsync(null);

      Click(window, Find<Button>(window, "CheckAgainButton"));

      apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
      Assert.Equal("API reachable at http://api.test/ (sign-in required).", Find<TextBlock>(window, "StatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CheckingIndicator_WhileProbing_IsVisibleThenHidden()
  {
    TaskCompletionSource<ApiStatus> probe = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).Returns(probe.Task);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      ProgressBar indicator = Find<ProgressBar>(window, "CheckingIndicator");
      Assert.False(indicator.IsVisible);

      Task running = viewModel.CheckApiCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      Assert.True(indicator.IsVisible);

      probe.SetResult(ApiStatus.Reachable);
      await running;
      Dispatcher.UIThread.RunJobs();
      Assert.False(indicator.IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void Title_Always_IsScrinium()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Assert.Equal("Scrinium", window.Title);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_SignInRequired_SavesPng()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.SignInRequired);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      await viewModel.CheckApiCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      string path = ViewCapture.SavePng(window, "main-window-sign-in-required");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void SignInButton_SignedOut_IsShownAndSignedInControlsHidden()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Assert.True(Find<Button>(window, "SignInButton").IsVisible);
      Assert.False(Find<Button>(window, "SignOutButton").IsVisible);
      Assert.False(Find<TextBlock>(window, "SignedInText").IsVisible);
      Assert.False(Find<TextBlock>(window, "SigningInText").IsVisible);
      Assert.False(Find<TextBlock>(window, "SignInErrorText").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SignInButton_Clicked_ShowsSigningInThenTheSignedInUser()
  {
    TaskCompletionSource<SignInResult> pending = new();
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).Returns(pending.Task);
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, flow.Object);
    try
    {
      Button signIn = Find<Button>(window, "SignInButton");

      Click(window, signIn);

      Assert.True(Find<TextBlock>(window, "SigningInText").IsVisible);
      Assert.False(signIn.IsEffectivelyEnabled);
      flow.Verify(f => f.SignInAsync(It.IsAny<CancellationToken>()), Times.Once);

      pending.SetResult(new SignInResult("access-123", null, IdToken("devuser")));
      await WaitForAsync(() => viewModel.IsSignedIn && viewModel.Status == ApiStatus.Reachable);

      Assert.Equal("Signed in as devuser", Find<TextBlock>(window, "SignedInText").Text);
      Assert.True(Find<TextBlock>(window, "SignedInText").IsVisible);
      Assert.True(Find<Button>(window, "SignOutButton").IsVisible);
      Assert.False(signIn.IsVisible);
      Assert.False(Find<TextBlock>(window, "SigningInText").IsVisible);
      Assert.Equal("API reachable at http://api.test/.", Find<TextBlock>(window, "StatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SignInButton_SignInFails_ShowsTheError()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new SignInException("Keycloak can't be reached."));
    (MainWindow window, MainWindowViewModel viewModel) = Show(new Mock<IScriniumApiClient>().Object, flow.Object);
    try
    {
      Click(window, Find<Button>(window, "SignInButton"));
      await WaitForAsync(() => viewModel.HasSignInError);

      TextBlock error = Find<TextBlock>(window, "SignInErrorText");
      Assert.True(error.IsVisible);
      Assert.Equal("Keycloak can't be reached.", error.Text);
      Assert.True(Find<Button>(window, "SignInButton").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SignOutButton_Clicked_ShowsSignInAgain()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, IdToken("devuser")));
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Reachable)
      .ReturnsAsync(ApiStatus.SignInRequired);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, flow.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      Click(window, Find<Button>(window, "SignOutButton"));
      await WaitForAsync(() => viewModel.Status == ApiStatus.SignInRequired);

      Assert.True(Find<Button>(window, "SignInButton").IsVisible);
      Assert.False(Find<Button>(window, "SignOutButton").IsVisible);
      Assert.False(Find<TextBlock>(window, "SignedInText").IsVisible);
      Assert.Equal("API reachable at http://api.test/ (sign-in required).", Find<TextBlock>(window, "StatusText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_SignedIn_SavesPng()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, IdToken("devuser")));
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, flow.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      string path = ViewCapture.SavePng(window, "main-window-signed-in");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void SearchControls_SignedOut_AreDisabledAndNoDropHint()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Assert.False(Find<TextBox>(window, "SearchBox").IsEffectivelyEnabled);
      Assert.False(Find<Button>(window, "SearchButton").IsEffectivelyEnabled);
      Assert.False(Find<Button>(window, "UploadButton").IsEffectivelyEnabled);
      Assert.False(Find<TextBlock>(window, "DropHint").IsVisible);
      Assert.Null(window.FindControl<TextBlock>("ComeNextText"));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchControls_SignedIn_AreEnabledAndShowTheDropHint()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.True(Find<TextBox>(window, "SearchBox").IsEffectivelyEnabled);
      Assert.True(Find<Button>(window, "SearchButton").IsEffectivelyEnabled);
      Assert.True(Find<Button>(window, "UploadButton").IsEffectivelyEnabled);
      Assert.True(Find<TextBlock>(window, "DropHint").IsVisible);
      Assert.Equal("No documents found.", Find<TextBlock>(window, "ResultSummaryText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchButton_TypedQueryAndClicked_ShowsTheResultsAndSummary()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.SearchAsync("invoice", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(3, 0, 50, [Hit(10423, 1), Hit(null, 1), Hit(10424, 3)]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<TextBox>(window, "SearchBox"));
      window.KeyTextInput("invoice");

      Click(window, Find<Button>(window, "SearchButton"));
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);

      Assert.Equal("invoice", viewModel.Search.Query);
      ListBox results = Find<ListBox>(window, "ResultsList");
      Assert.Equal(3, results.ItemCount);
      List<string?> texts = TextsIn(results);
      Assert.Contains("Document 10423", texts);
      Assert.Contains("Document ?", texts);
      Assert.Contains("Page 3", texts);
      Assert.Equal("3 documents", Find<TextBlock>(window, "ResultSummaryText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchBox_EnterPressed_RunsTheSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, 50, [Hit(88, 1)]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<TextBox>(window, "SearchBox"));
      window.KeyTextInput("tax");

      window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);

      apiClient.Verify(c => c.SearchAsync("tax", It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal("1 document", Find<TextBlock>(window, "ResultSummaryText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchErrorText_SearchFails_ShowsTheSentence()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached."));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      TextBlock error = Find<TextBlock>(window, "SearchErrorText");
      Assert.True(error.IsVisible);
      Assert.Equal("The API cannot be reached.", error.Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultsList_ScrolledToTheEnd_LoadsTheNextPage()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 120, count: 50);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      ScrollViewer scroll = Find<ListBox>(window, "ResultsList").GetVisualDescendants().OfType<ScrollViewer>().First();
      Assert.True(scroll.Extent.Height > 3 * scroll.Viewport.Height, "The first page should fill more than three viewports.");
      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);

      scroll.Offset = new Vector(0, scroll.Extent.Height - scroll.Viewport.Height);
      await WaitForAsync(() => viewModel.Search.Results.Count == 100);

      apiClient.Verify(c => c.SearchAsync(string.Empty, It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 50, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal("120 documents", Find<TextBlock>(window, "ResultSummaryText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task UploadButton_Clicked_ListsThePickedFilesWithTheirFinalStates()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "Invoice.pdf", "application/pdf", It.IsAny<CancellationToken>())).ReturnsAsync(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    apiClient.Setup(c => c.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Ready, null));
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync([UploadSource("Invoice.pdf"), UploadSource("notes.xyz")]);
    FakeTimeProvider uploadClock = new();
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object, uploadClock);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      Click(window, Find<Button>(window, "UploadButton"));
      await WaitForAsync(() => viewModel.Upload.Uploads.Count == 2 && !viewModel.Upload.IsUploading);
      uploadClock.Advance(UploadViewModel.FastPollInterval);
      await WaitForAsync(() => viewModel.Upload.Uploads[0].State == UploadState.Done);

      ListBox uploads = Find<ListBox>(window, "UploadsList");
      Assert.Equal(2, uploads.ItemCount);
      List<string?> texts = TextsIn(uploads);
      Assert.Contains("Invoice.pdf", texts);
      Assert.Contains("Done", texts);
      Assert.Contains("Uploaded. It appears in search once it has been indexed.", texts);
      Assert.Contains("notes.xyz", texts);
      Assert.Contains("Failed", texts);
      Assert.Contains("Scrinium accepts PDF, JPEG, PNG, TIFF, DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP files.", texts);
      Assert.False(Find<TextBlock>(window, "DropHint").IsVisible);
      picker.Verify(p => p.PickFilesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task UploadsList_FileBeingProcessed_ShowsProcessing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    apiClient.Setup(c => c.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Processing, null));
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([UploadSource("Invoice.pdf")]);
    FakeTimeProvider uploadClock = new();
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object, uploadClock);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      Click(window, Find<Button>(window, "UploadButton"));
      await WaitForAsync(() => viewModel.Upload.Uploads.Count == 1 && !viewModel.Upload.IsUploading);
      uploadClock.Advance(UploadViewModel.FastPollInterval);
      Dispatcher.UIThread.RunJobs();

      List<string?> texts = TextsIn(Find<ListBox>(window, "UploadsList"));
      Assert.Contains("Invoice.pdf", texts);
      Assert.Contains("Processing...", texts);
      Assert.DoesNotContain("Done", texts);
      ViewCapture.SavePng(window, "main-window-upload-processing");
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Window_FilesDropped_UploadsTheFilesAndSkipsFolders()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Mock<IStorageFolder> folder = new();
      folder.Setup(f => f.Name).Returns("Scans");

      Drop(window, StorageFile("scan.png", size: 3).Object, folder.Object, StorageFile("fax.tiff", size: 5).Object);
      await WaitForAsync(() => viewModel.Upload.Uploads.Count == 2 && !viewModel.Upload.IsUploading);

      Assert.Equal(["scan.png", "fax.tiff"], viewModel.Upload.Uploads.Select(u => u.FileName));
      Assert.All(viewModel.Upload.Uploads, u => Assert.Equal(UploadState.Processing, u.State));
      apiClient.Verify(c => c.UploadAsync(It.IsAny<Stream>(), "scan.png", "image/png", It.IsAny<CancellationToken>()), Times.Once);
      apiClient.Verify(c => c.UploadAsync(It.IsAny<Stream>(), "fax.tiff", "image/tiff", It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal(2, Find<ListBox>(window, "UploadsList").ItemCount);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void Window_FilesDroppedWhileSignedOut_UploadsNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      Drop(window, StorageFile("scan.png", size: 3).Object);
      Dispatcher.UIThread.RunJobs();

      Assert.Empty(viewModel.Upload.Uploads);
      apiClient.Verify(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
    finally
    {
      window.Close();
    }
  }

  [Theory]
  [InlineData(0, 400, 2500, false)]
  [InlineData(1700, 400, 2500, true)]
  [InlineData(1699, 400, 2500, false)]
  [InlineData(2100, 400, 2500, true)]
  [InlineData(0, 400, 300, true)]
  [InlineData(0, 0, 0, true)]
  public void IsNearEnd_Positions_LoadWithinOneViewportOfTheEnd(double offset, double viewport, double extent, bool expected)
  {
    Assert.Equal(expected, MainWindow.IsNearEnd(offset, viewport, extent));
  }

  [AvaloniaFact]
  public async Task ResultsList_HitWithFacts_ShowsTheThumbnailFactsAndHighlightedSnippet()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchHit hit = FactsHit(10423, 3, "Invoice.pdf", [new SnippetPart("Total due ", false), new SnippetPart("tax", true)]);
    AnswerSearchWith(apiClient, hit);
    apiClient.Setup(c => c.GetThumbnailAsync(hit.SheetId, It.IsAny<CancellationToken>())).ReturnsAsync(TestImages.Png(Colors.LightSteelBlue, 30, 42));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1 && viewModel.Search.Results[0].Image is not null);
      Control row = ResultRow(window, 0);

      Assert.Contains("Document 10423 · Invoice.pdf", TextsIn(row));
      Assert.Contains("PDF", TextsIn(row));
      Assert.Contains("No. 10423", TextsIn(row));
      Assert.Contains("Page 3 · Uploaded 1 Dec 2026", TextsIn(row));
      Image thumbnail = row.GetVisualDescendants().OfType<Image>().Single();
      Assert.NotNull(thumbnail.Source);
      SnippetTextBlock snippet = row.GetVisualDescendants().OfType<SnippetTextBlock>().Single();
      Assert.True(snippet.IsVisible);
      Assert.NotNull(snippet.Inlines);
      Run match = snippet.Inlines.OfType<Run>().Single(r => r.Text == "tax");
      Assert.Equal(FontWeight.SemiBold, match.FontWeight);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultsList_HitWithoutSnippet_HidesTheSnippetLine()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearchWith(apiClient, FactsHit(7, 1, "Scan.png", null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);

      SnippetTextBlock snippet = ResultRow(window, 0).GetVisualDescendants().OfType<SnippetTextBlock>().Single();
      Assert.False(snippet.IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultsList_Row_HasTheAccessibleName()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearchWith(apiClient, FactsHit(10423, 1, "Invoice.pdf", null));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);

      Assert.Equal("Document 10423 · Invoice.pdf, PDF, page 1, uploaded 1 December 2026", AutomationProperties.GetName(ResultRow(window, 0)));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FiltersButton_ClickedTwice_HidesThenShowsThePanelThatStartsOpen()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Assert.True(Find<Border>(window, "FiltersPanel").IsVisible);

      Click(window, Find<ToggleButton>(window, "FiltersButton"));
      Assert.False(Find<Border>(window, "FiltersPanel").IsVisible);

      Click(window, Find<ToggleButton>(window, "FiltersButton"));
      Assert.True(Find<Border>(window, "FiltersPanel").IsVisible);
      Assert.Equal("Filters", Find<ToggleButton>(window, "FiltersButton").Content);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task FilterFileNameBox_TypedTickedPdfAndEnterPressed_SearchesWithTheFilters()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, FileTypeCheckBox(window, "PDF"));
      // Below the dock's tab strip the box can sit under the fold of the filter column: scroll to it
      // as a user would.
      TextBox fileNameBox = Find<TextBox>(window, "FilterFileNameBox");
      fileNameBox.BringIntoView();
      Click(window, fileNameBox);
      window.KeyTextInput("march");

      window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      apiClient.Verify(
        c => c.SearchAsync(string.Empty, It.Is<SearchFilters>(f => f.FileName == "march" && f.ContentTypes.Count == 1 && f.ContentTypes[0] == "application/pdf"), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()),
        Times.Once);
      Assert.Equal("Filters (2)", Find<ToggleButton>(window, "FiltersButton").Content);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchButton_UploadFromAfterTo_ShowsTheErrorAndDoesNotSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Find<CalendarDatePicker>(window, "FilterUploadedFrom").SelectedDate = new DateTime(2026, 12, 2);
      Find<CalendarDatePicker>(window, "FilterUploadedTo").SelectedDate = new DateTime(2026, 12, 1);

      Click(window, Find<Button>(window, "SearchButton"));

      TextBlock error = Find<TextBlock>(window, "SearchErrorText");
      Assert.True(error.IsVisible);
      Assert.Equal(SearchFiltersViewModel.UploadedRangeError, error.Text);
      // Only the search made by signing in.
      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ClearFiltersButton_Clicked_ClearsTheControls()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, FileTypeCheckBox(window, "TIFF"));
      Click(window, Find<TextBox>(window, "FilterAuthorBox"));
      window.KeyTextInput("doe");
      Find<CalendarDatePicker>(window, "FilterCreatedFrom").SelectedDate = new DateTime(2020, 1, 1);
      Dispatcher.UIThread.RunJobs();

      Click(window, Find<Button>(window, "ClearFiltersButton"));
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      Assert.True(string.IsNullOrEmpty(Find<TextBox>(window, "FilterAuthorBox").Text));
      Assert.False(FileTypeCheckBox(window, "TIFF").IsChecked);
      Assert.Null(Find<CalendarDatePicker>(window, "FilterCreatedFrom").SelectedDate);
      Assert.Equal("Filters", Find<ToggleButton>(window, "FiltersButton").Content);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_SearchResults_SavesPng()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(4, 0, 50,
      [
        FactsHit(10423, 1, "Invoice_2026-11.pdf", [new SnippetPart("The ", false), new SnippetPart("invoice", true), new SnippetPart(" total is due within 30 days of receipt.", false)]),
        FactsHit(10424, 3, "Scan-0042.tif", [new SnippetPart("Please pay this ", false), new SnippetPart("invoice", true), new SnippetPart(" by the end of the month.", false)]),
        FactsHit(9001, 1, "Photo.jpg", null),
        Hit(null, 1),
      ]));
    byte[] thumbnail = TestImages.Png(Colors.LightSteelBlue, 30, 42);
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(thumbnail);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([UploadSource("Scan-0001.png")]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      viewModel.Search.Query = "invoice";
      viewModel.Search.Filters.IsOpen = true;
      viewModel.Search.Filters.FileTypes[0].IsSelected = true;
      await viewModel.Upload.PickAndUploadCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 4 && viewModel.Search.Results.All(r => r.Image is not null));

      string path = ViewCapture.SavePng(window, "main-window-search-results");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultsList_DoubleClick_OpensAndActivatesADocumentTabAtThatSheet()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, Guid childId) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, new SearchHit(bundleId, bundleId, 1, 10423), new SearchHit(childId, bundleId, 2, 10423));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Control secondRow = ResultRow(window, 1);

      DoubleClick(window, secondRow);
      await WaitForAsync(() => IsDocumentShown(viewModel));

      Assert.True(Find<DockPanel>(window, "ViewerPanel").IsEffectivelyVisible);
      Assert.False(IsShown(window, "ResultsPanel"));
      Assert.Contains("Document 10423", TextsIn(TabItem(window, Active(viewModel))));
      Assert.True(TabItem(window, Active(viewModel)).IsActive);
      Assert.Equal("Page 2 of 2", ShownPage(window));
      Assert.Equal(PdfOf(childId), Find<PdfPageView>(window, "PageView").Pdf);
      Assert.Contains(PdfPageView.PlaceholderText, TextsIn(Find<PdfPageView>(window, "PageView")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ResultsList_EnterOnSelectedRow_OpensADocumentTab()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, new SearchHit(bundleId, bundleId, 1, 10423));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Find<ListBox>(window, "ResultsList").SelectedIndex = 0;
      ResultRow(window, 0).Focus();
      Dispatcher.UIThread.RunJobs();

      window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      await WaitForAsync(() => IsDocumentShown(viewModel));

      Assert.Equal("Page 1 of 2", ShownPage(window));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ViewerButtons_Clicked_FlipPagesAndUpdateTheLabel()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, Guid childId) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Assert.False(Find<Button>(window, "PreviousPageButton").IsEffectivelyEnabled);

      Click(window, Find<Button>(window, "NextPageButton"));
      await WaitForAsync(() => Active(viewModel).CurrentIndex == 1 && !Active(viewModel).IsLoading);
      Assert.Equal("Page 2 of 2", ShownPage(window));
      Assert.Equal(PdfOf(childId), Find<PdfPageView>(window, "PageView").Pdf);
      Assert.False(Find<Button>(window, "NextPageButton").IsEffectivelyEnabled);

      Click(window, Find<Button>(window, "PreviousPageButton"));
      await WaitForAsync(() => Active(viewModel).CurrentIndex == 0);
      Assert.Equal("Page 1 of 2", ShownPage(window));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ViewerPanel_ArrowKeys_FlipPages()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Assert.True(Find<DockPanel>(window, "ViewerPanel").IsFocused);

      window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
      await WaitForAsync(() => Active(viewModel).CurrentIndex == 1);
      Assert.Equal("Page 2 of 2", ShownPage(window));

      window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
      await WaitForAsync(() => Active(viewModel).CurrentIndex == 0);
      Assert.Equal("Page 1 of 2", ShownPage(window));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ViewerPanel_Escape_ActivatesSearchAndKeepsTheDocumentOpen()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, new SearchHit(bundleId, bundleId, 1, 10423));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await OpenDocumentAsync(window, viewModel, bundleId);

      DocumentViewModel document = Active(viewModel);

      window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      Dispatcher.UIThread.RunJobs();

      Assert.True(viewModel.Documents.IsSearchActive);
      Assert.Same(document, Assert.Single(viewModel.Documents.Documents));
      Assert.False(IsShown(window, "ViewerPanel"));
      Assert.True(Find<DockPanel>(window, "ResultsPanel").IsEffectivelyVisible);
      Assert.Equal(1, Find<ListBox>(window, "ResultsList").ItemCount);
      Assert.True(Find<ListBox>(window, "ResultsList").IsKeyboardFocusWithin);
      Assert.Contains("Document 10423", TextsIn(TabItem(window, document)));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ViewerErrorText_PageMissing_ShowsTheSentence()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    apiClient.Setup(c => c.GetPagePdfAsync(bundleId, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("This page isn't available.", System.Net.HttpStatusCode.NotFound));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);

      TextBlock error = Find<TextBlock>(window, "ViewerErrorText");
      Assert.True(error.IsVisible);
      Assert.Equal("This page isn't available.", error.Text);
      Assert.True(Find<Button>(window, "NextPageButton").IsEffectivelyEnabled);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_Viewer_SavesPng()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    AnswerSearchWith(apiClient, new SearchHit(bundleId, bundleId, 1, 10423));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await OpenDocumentAsync(window, viewModel, bundleId);

      // The page itself is drawn by the native web view; here its placeholder stands in.
      string path = ViewCapture.SavePng(window, "main-window-viewer");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ThumbnailList_ViewerOpened_ShowsOneEntryPerSheetWithItsImageAndLabel()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 4);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);

      ItemsControl list = Find<ItemsControl>(window, "ThumbnailList");
      Assert.Equal(4, list.ItemCount);
      Button first = ThumbnailButton(window, 0);
      Assert.Contains("1", first.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
      Assert.Equal("Page 1", AutomationProperties.GetName(first));
      Image image = first.GetVisualDescendants().OfType<Image>().Single();
      await WaitForAsync(() => image.Source is not null);
      Assert.Equal(new Size(30, 42), Assert.IsType<Bitmap>(image.Source).Size);
      Assert.Contains("current", ThumbnailFrame(window, 0).Classes);
      Assert.DoesNotContain("current", ThumbnailFrame(window, 1).Classes);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ThumbnailList_ThirdEntryClicked_ShowsThatPageAndArrowKeysStillFlip()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 4);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);
      Find<ItemsControl>(window, "ThumbnailList").ScrollIntoView(2);

      Click(window, ThumbnailButton(window, 2));
      await WaitForAsync(() => Active(viewModel).CurrentIndex == 2 && !Active(viewModel).IsLoading);

      Assert.Equal("Page 3 of 4", ShownPage(window));
      Assert.Equal(PdfOf(sheets[2]), Find<PdfPageView>(window, "PageView").Pdf);
      Assert.Contains("current", ThumbnailFrame(window, 2).Classes);
      Assert.DoesNotContain("current", ThumbnailFrame(window, 1).Classes);
      Assert.False(Active(viewModel).Thumbnails[0].IsCurrent); // Scrolled out: the strip has no container for it.
      Assert.True(Find<DockPanel>(window, "ViewerPanel").IsFocused);

      window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
      await WaitForAsync(() => Active(viewModel).CurrentIndex == 3);
      Assert.Equal("Page 4 of 4", ShownPage(window));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task ThumbnailList_EndPressed_ScrollsTheLastThumbnailIntoView()
  {
    Mock<IScriniumApiClient> apiClient = new();
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 512, 8);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);
      ScrollViewer scroller = Find<ScrollViewer>(window, "ThumbnailScroller");
      Assert.Equal(0, scroller.Offset.Y);

      window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
      await WaitForAsync(() => Active(viewModel).CurrentIndex == 7 && !Active(viewModel).IsLoading);
      Dispatcher.UIThread.RunJobs();

      Assert.True(scroller.Offset.Y > 0);
      Button last = ThumbnailButton(window, 7);
      Point top = last.TranslatePoint(new Point(0, 0), scroller) ?? throw new InvalidOperationException("Not in the strip.");
      Assert.InRange(top.Y, 0, scroller.Viewport.Height - last.Bounds.Height);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_ViewerWithThumbnails_SavesPng()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    List<Guid> sheets = AnswerBundleWithThumbnails(apiClient, 513, 4);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, sheets[0]);
      Find<ItemsControl>(window, "ThumbnailList").ScrollIntoView(1);
      Click(window, ThumbnailButton(window, 1));
      await WaitForAsync(() => Active(viewModel).CurrentIndex == 1 && !Active(viewModel).IsLoading);

      // The page itself is drawn by the native web view; here its placeholder stands in.
      string path = ViewCapture.SavePng(window, "main-window-viewer-thumbnails");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void Window_Opened_HasTheLogoIconAndAMinimumSize()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Assert.NotNull(window.Icon);
      Assert.Equal(1100, window.MinWidth);
      Assert.Equal(680, window.MinHeight);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void EmptyStates_SignedOut_ShowOnlyTheSignInState()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Assert.True(Find<StackPanel>(window, "SignedOutState").IsVisible);
      Assert.False(Find<StackPanel>(window, "StartState").IsVisible);
      Assert.False(Find<StackPanel>(window, "NoResultsState").IsVisible);
      Assert.Contains("Sign in to search your documents", TextsIn(Find<StackPanel>(window, "SignedOutState")));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task StartState_SignedInAndNoSearchAnswered_IsShown()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 1, count: 1);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      viewModel.Search.Clear();
      Dispatcher.UIThread.RunJobs();

      Assert.True(Find<StackPanel>(window, "StartState").IsVisible);
      Assert.False(Find<StackPanel>(window, "SignedOutState").IsVisible);
      Assert.False(Find<StackPanel>(window, "NoResultsState").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task NoResultsState_EmptyAnswer_IsShownWithoutClearFilters()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.True(Find<StackPanel>(window, "NoResultsState").IsVisible);
      Assert.False(Find<StackPanel>(window, "StartState").IsVisible);
      Assert.False(Find<Button>(window, "EmptyClearFiltersButton").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task EmptyClearFiltersButton_FilterSetAndClicked_ClearsTheFiltersAndSearchesAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      viewModel.Search.Filters.FileName = "march";
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      Button clear = Find<Button>(window, "EmptyClearFiltersButton");
      Dispatcher.UIThread.RunJobs();
      Assert.True(clear.IsVisible);

      Click(window, clear);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      Assert.False(viewModel.Search.Filters.HasActiveFilters);
      Assert.False(clear.IsVisible);
      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), SearchFilters.None, It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task NoResultsState_Hits_IsHidden()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.False(Find<StackPanel>(window, "NoResultsState").IsVisible);
      Assert.False(Find<StackPanel>(window, "StartState").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task SearchErrorPanel_SearchFails_ShowsTheErrorAndNoEmptyState()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached."));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.True(Find<StackPanel>(window, "SearchErrorPanel").IsVisible);
      Assert.False(Find<StackPanel>(window, "StartState").IsVisible);
      Assert.False(Find<StackPanel>(window, "NoResultsState").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData(ApiStatus.Reachable, true, false, false)]
  [InlineData(ApiStatus.SignInRequired, true, false, false)]
  [InlineData(ApiStatus.Error, false, true, true)]
  [InlineData(ApiStatus.Unreachable, false, true, true)]
  public async Task ConnectionDotAndInfoBar_CheckFinished_FollowTheStatus(ApiStatus status, bool reachable, bool problem, bool infoBar)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      await viewModel.CheckApiCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Avalonia.Controls.Shapes.Ellipse dot = Find<Avalonia.Controls.Shapes.Ellipse>(window, "ConnectionDot");
      Assert.Equal(reachable, dot.Classes.Contains("reachable"));
      Assert.Equal(problem, dot.Classes.Contains("problem"));
      Assert.Equal(viewModel.StatusText, ToolTip.GetTip(dot));
      Assert.Equal(infoBar, Find<Border>(window, "InfoBar").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task UserAvatar_SignedIn_ShowsTheInitial()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      Assert.False(Find<Border>(window, "UserAvatar").IsVisible);

      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Border avatar = Find<Border>(window, "UserAvatar");
      Assert.True(avatar.IsVisible);
      Assert.Equal(["D"], TextsIn(avatar));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("StripToggle", "Show the page strip")]
  [InlineData("PreviousPageButton", "Previous page")]
  [InlineData("PageBox", "Page number")]
  [InlineData("NextPageButton", "Next page")]
  [InlineData("ZoomOutButton", "Zoom out")]
  [InlineData("ZoomBox", "Zoom")]
  [InlineData("ZoomInButton", "Zoom in")]
  [InlineData("RotateButton", "Rotate")]
  [InlineData("FindInDocumentBox", "Find in document")]
  [InlineData("FindPreviousButton", "Previous matching page")]
  [InlineData("FindNextButton", "Next matching page")]
  [InlineData("OcrTextLayerButton", "Show OCR text")]
  public async Task DocumentTabIconButtons_DocumentOpen_HaveAnAccessibleNameAndTooltip(string name, string accessibleName)
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);

      Control button = Find<Control>(window, name);

      Assert.Equal(accessibleName, AutomationProperties.GetName(button));
      Assert.NotNull(ToolTip.GetTip(button));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("SignOutButton", "Sign out")]
  [InlineData("UploadsPaneButton", "Uploads pane")]
  [InlineData("SearchButton", "Search")]
  public void IconButtons_Always_HaveAnAccessibleNameAndTooltip(string name, string accessibleName)
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Control button = Find<Control>(window, name);

      Assert.Equal(accessibleName, AutomationProperties.GetName(button));
      Assert.NotNull(ToolTip.GetTip(button));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task UploadsPaneButton_Clicked_CollapsesAndReopensThePane()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Border pane = Find<Border>(window, "UploadsPane");
      ToggleButton toggle = Find<ToggleButton>(window, "UploadsPaneButton");
      Assert.True(pane.IsVisible);

      Click(window, toggle);
      Assert.False(pane.IsVisible);
      Assert.False(viewModel.Upload.IsPaneOpen);

      Click(window, toggle);
      Assert.True(pane.IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DropOverlay_FilesDraggedOverThenLeave_ShowsThenHides()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Border overlay = Find<Border>(window, "DropOverlay");
      DataTransfer data = new();
      data.Add(DataTransferItem.CreateFile(StorageFile("a.pdf", 4).Object));
      Point center = new(window.Bounds.Width / 2, window.Bounds.Height / 2);
      Assert.False(overlay.IsVisible);

      window.DragDrop(center, RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.None);
      window.DragDrop(center, RawDragEventType.DragOver, data, DragDropEffects.Copy, RawInputModifiers.None);
      Assert.True(overlay.IsVisible);

      window.DragDrop(new Point(-10, -10), RawDragEventType.DragLeave, data, DragDropEffects.Copy, RawInputModifiers.None);
      Assert.False(overlay.IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DropOverlay_FilesDropped_IsHiddenAfterTheDrop()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      Drop(window, StorageFile("a.pdf", 4).Object);

      Assert.False(Find<Border>(window, "DropOverlay").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void DropOverlay_SignedOut_StaysHidden()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      DataTransfer data = new();
      data.Add(DataTransferItem.CreateFile(StorageFile("a.pdf", 4).Object));
      Point center = new(window.Bounds.Width / 2, window.Bounds.Height / 2);

      window.DragDrop(center, RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.None);
      window.DragDrop(center, RawDragEventType.DragOver, data, DragDropEffects.Copy, RawInputModifiers.None);

      Assert.False(Find<Border>(window, "DropOverlay").IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task Screenshot_DarkTheme_SavesPngs()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    Guid bundleId = AnswerBundleWithThumbnails(apiClient, 513, 3)[0];
    AnswerSearchWith(apiClient,
      FactsHit(10423, 1, "Invoice_2026-11.pdf", [new SnippetPart("The ", false), new SnippetPart("invoice", true), new SnippetPart(" total is due within 30 days.", false)]) with { BundleId = bundleId, SheetId = bundleId },
      FactsHit(9001, 1, "Photo.jpg", null) with { ContentType = "image/jpeg" });
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      // Only this window: the app-wide theme stays as it is for the other tests.
      window.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
      string signedOut = ViewCapture.SavePng(window, "main-window-dark-signed-out");

      await viewModel.SignInCommand.ExecuteAsync(null);
      viewModel.Search.Filters.IsOpen = true;
      await WaitForAsync(() => viewModel.Search.Results.Count == 2 && viewModel.Search.Results.All(r => r.Image is not null));
      string results = ViewCapture.SavePng(window, "main-window-dark-search-results");

      await OpenDocumentAsync(window, viewModel, bundleId);
      await WaitForAsync(() => Active(viewModel).Thumbnails.All(t => t.Image is not null));
      string viewer = ViewCapture.SavePng(window, "main-window-dark-viewer");

      Assert.All([signedOut, results, viewer], path => Assert.True(new FileInfo(path).Length > 0));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void RailSearch_Always_IsTheActiveEnabledEntry()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Button search = Find<Button>(window, "RailSearch");

      Assert.True(search.IsEffectivelyEnabled);
      Assert.Contains("active", search.Classes);
      Assert.Equal("Search", AutomationProperties.GetName(search));
    }
    finally
    {
      window.Close();
    }
  }

  // UI-28: the tooltip names the PLAN items that build the area (was a plain "Coming soon", UI-16).
  [AvaloniaTheory]
  [InlineData("RailHome", "Home", "UI-23")]
  [InlineData("RailSaved", "Saved", "SEARCH-18")]
  [InlineData("RailTags", "Tags", "LATER-1, UI-22")]
  [InlineData("RailInbox", "Inbox", "INBOX-1")]
  [InlineData("RailProcessing", "Processing", "UI-20")]
  [InlineData("RailAudit", "Audit", "AUDIT-2")]
  [InlineData("RailAdmin", "Admin", "UI-22")]
  public void RailEntry_NotBuiltYet_IsDisabledAndNamesItsPlanItems(string name, string label, string planIds)
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      Button entry = Find<Button>(window, name);

      Assert.False(entry.IsEffectivelyEnabled);
      Assert.DoesNotContain("active", entry.Classes);
      Assert.StartsWith($"Coming soon: {label} ({planIds})\n", ToolTip.GetTip(entry) as string, StringComparison.Ordinal);
      Assert.True(ToolTip.GetShowOnDisabled(entry));
      Assert.Equal(label + ", coming soon", AutomationProperties.GetName(entry));
      Assert.Contains(label, TextsIn(entry));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task RailEntry_DisabledClicked_ChangesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);

      Click(window, Find<Button>(window, "RailHome"));

      Assert.True(Find<DockPanel>(window, "ResultsPanel").IsEffectivelyVisible);
      Assert.Equal(3, Find<ListBox>(window, "ResultsList").ItemCount);
      Assert.Empty(viewModel.Documents.Documents);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CtrlK_FromTheResults_FocusesTheSearchBox()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 3, count: 3);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 3);
      Click(window, ResultRow(window, 1));
      Assert.True(ResultRow(window, 1).IsFocused);

      PressCtrlK(window);

      Assert.True(Find<TextBox>(window, "SearchBox").IsFocused);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task CtrlK_FromTheViewer_FocusesTheSearchBox()
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerViewer(apiClient, 10423);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenDocumentAsync(window, viewModel, bundleId);
      Assert.True(Find<DockPanel>(window, "ViewerPanel").IsFocused);

      PressCtrlK(window);

      Assert.True(Find<TextBox>(window, "SearchBox").IsFocused);
      Assert.False(viewModel.Documents.IsSearchActive);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public void CtrlK_SignedOut_LeavesTheDisabledSearchBoxUnfocused()
  {
    (MainWindow window, _) = Show(new Mock<IScriniumApiClient>().Object);
    try
    {
      PressCtrlK(window);

      Assert.False(Find<TextBox>(window, "SearchBox").IsFocused);
    }
    finally
    {
      window.Close();
    }
  }

  [Theory]
  [InlineData(Key.K, KeyModifiers.Control, true)]
  [InlineData(Key.K, KeyModifiers.None, false)]
  [InlineData(Key.K, KeyModifiers.Control | KeyModifiers.Shift, false)]
  [InlineData(Key.J, KeyModifiers.Control, false)]
  public void IsFocusSearchGesture_Keys_OnlyCtrlK(Key key, KeyModifiers modifiers, bool expected)
  {
    Assert.Equal(expected, MainWindow.IsFocusSearchGesture(key, modifiers));
  }

  [Theory]
  [InlineData(1440, 900, 1920, 1040, false)]
  [InlineData(1440, 900, 1440, 900, false)]
  [InlineData(1440, 900, 1366, 728, true)]
  [InlineData(1440, 900, 1600, 860, true)]
  public void ShouldMaximize_WorkArea_MaximizesOnlyWhenTheWindowDoesNotFit(double width, double height, double workWidth, double workHeight, bool expected)
  {
    Assert.Equal(expected, MainWindow.ShouldMaximize(new Size(width, height), new Size(workWidth, workHeight)));
  }

  // UI-19: a floating window's title.
  [Theory]
  [InlineData("Document 10423", "Document 10423 · Scrinium")]
  [InlineData("Document 10423 · Scrinium", "Document 10423 · Scrinium")]
  [InlineData(null, "Scrinium")]
  [InlineData("  ", "Scrinium")]
  public void FloatingWindowTitle_TabTitle_EndsWithTheAppsNameOnce(string? tabTitle, string expected)
  {
    Assert.Equal(expected, MainWindow.FloatingWindowTitle(tabTitle));
  }

  [AvaloniaTheory]
  [InlineData(ApiStatus.Reachable, "Connected to api.test")]
  [InlineData(ApiStatus.SignInRequired, "Connected to api.test")]
  [InlineData(ApiStatus.Error, "The API at http://api.test/ answered with an error.")]
  [InlineData(ApiStatus.Unreachable, "The API at http://api.test/ cannot be reached. Is it running?")]
  public async Task StatusBar_CheckFinished_ShowsTheHostOrTheProblem(ApiStatus status, string expected)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object);
    try
    {
      await viewModel.CheckApiCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      Assert.Equal(expected, Find<TextBlock>(window, "ConnectionText").Text);
      Assert.True(Find<TextBlock>(window, "ConnectionText").IsEffectivelyVisible);
      Assert.True(Find<TextBlock>(window, "AccessNoteText").IsEffectivelyVisible);
      Assert.Equal("Results filtered by your access", Find<TextBlock>(window, "AccessNoteText").Text);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task StatusBar_UploadsRunning_ShowsTheirCountOnlyWhileTheyRun()
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 0, count: 0);
    TaskCompletionSource<UploadAccepted> accepted = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(accepted.Task);
    apiClient.Setup(c => c.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Ready, null));
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([UploadSource("a.pdf"), UploadSource("b.pdf")]);
    FakeTimeProvider uploadClock = new();
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object, uploadClock);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      StackPanel panel = Find<StackPanel>(window, "ActiveUploadsPanel");
      Assert.False(panel.IsVisible);

      Click(window, Find<Button>(window, "UploadButton"));
      await WaitForAsync(() => viewModel.Upload.Uploads.Count == 2);

      Assert.True(panel.IsEffectivelyVisible);
      Assert.Equal("2 uploading", Find<TextBlock>(window, "ActiveUploadsText").Text);

      accepted.SetResult(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
      await WaitForAsync(() => !viewModel.Upload.IsUploading);
      uploadClock.Advance(UploadViewModel.FastPollInterval);
      await WaitForAsync(() => viewModel.Upload.Uploads.All(u => u.IsDone));

      Assert.False(panel.IsVisible);
    }
    finally
    {
      window.Close();
    }
  }

  // A real Ctrl+K press on whatever has the focus.
  private static void PressCtrlK(Window window)
  {
    window.KeyPress(Key.K, RawInputModifiers.Control, PhysicalKey.K, "k");
    window.KeyRelease(Key.K, RawInputModifiers.Control, PhysicalKey.K, "k");
    Dispatcher.UIThread.RunJobs();
  }

  // A bundle of count sheets, the first being the root. Thumbnails are real PNGs in alternating colors.
  private static List<Guid> AnswerBundleWithThumbnails(Mock<IScriniumApiClient> apiClient, long documentNumber, int count)
  {
    List<Guid> sheets = [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())];
    AnswerSearchWith(apiClient);
    apiClient.Setup(c => c.GetBundleSheetsAsync(sheets[0], It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(sheets[0], documentNumber, sheets.Select((id, i) => new BundleSheet(id, i + 1)).ToList()));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
    byte[] blue = TestImages.Png(Colors.LightSteelBlue, 30, 42);
    byte[] green = TestImages.Png(Colors.LightGreen, 30, 42);
    apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => sheets.IndexOf(id) % 2 == 0 ? blue : green);
    return sheets;
  }

  private static Button ThumbnailButton(Window window, int index)
  {
    Dispatcher.UIThread.RunJobs();
    Control container = Find<ItemsControl>(window, "ThumbnailList").ContainerFromIndex(index)
      ?? throw new InvalidOperationException($"No thumbnail {index}.");
    return container.GetVisualDescendants().OfType<Button>().First();
  }

  private static Border ThumbnailFrame(Window window, int index) =>
    ThumbnailButton(window, index).GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("thumbnailFrame"));

  // A two-page bundle: the root (hit's BundleId) and one child. Each page's PDF is its id's first bytes.
  private static (Guid BundleId, Guid ChildId) AnswerViewer(Mock<IScriniumApiClient> apiClient, long documentNumber)
  {
    Guid bundleId = Guid.NewGuid();
    Guid childId = Guid.NewGuid();

    // Signing in runs a search; Moq would answer an unset SearchAsync with null.
    AnswerSearchWith(apiClient);
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, documentNumber, [new BundleSheet(bundleId, 1), new BundleSheet(childId, 2)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
    return (bundleId, childId);
  }

  private static byte[] PdfOf(Guid sheetId) => sheetId.ToByteArray()[..4];

  private static void AnswerSearchWith(Mock<IScriniumApiClient> apiClient, params SearchHit[] hits)
  {
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(hits.Length, 0, 50, hits));
  }

  // Opens the bundle as the result row would and waits until its tab shows the first page.
  private static async Task OpenDocumentAsync(MainWindow window, MainWindowViewModel viewModel, Guid bundleId)
  {
    if (!viewModel.IsSignedIn)
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
    }

    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Page 1", bundleId, bundleId));
    await WaitForAsync(() => IsDocumentShown(viewModel) && IsShown(window, "ViewerPanel"));
  }

  // A fake clock in the computer's time zone: upload days read as with the real clock, and the
  // filter debounce runs only when a test advances it.
  private static FakeTimeProvider LocalClock()
  {
    FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    clock.SetLocalTimeZone(TimeZoneInfo.Local);
    return clock;
  }

  private static Control ResultRow(Window window, int index)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<ListBox>(window, "ResultsList").ContainerFromIndex(index)
      ?? throw new InvalidOperationException($"No result row {index}.");
  }

  // Two real clicks on the same spot, close enough in time for a double-click.
  // Near the left edge: the first click opens the preview, which narrows the results column, so a
  // row's centre can end up under the preview while its left part (the title) stays put.
  private static void DoubleClick(Window window, Control control)
  {
    Dispatcher.UIThread.RunJobs();
    Point center = control.TranslatePoint(new Point(Math.Min(24, control.Bounds.Width / 2), control.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The control is not in the window.");
    window.MouseDown(center, MouseButton.Left);
    window.MouseUp(center, MouseButton.Left);
    window.MouseDown(center, MouseButton.Left);
    window.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }

  private static void AnswerSearches(Mock<IScriniumApiClient> apiClient, long total, int count)
  {
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, SearchFilters _, SearchSort _, int offset, int limit, CancellationToken _) => new SearchPage(
        total,
        offset,
        limit,
        Enumerable.Range(offset, (int)Math.Max(0, Math.Min(count, total - offset))).Select(i => Hit(i + 1, 1)).ToList()));
  }

  private static SearchHit Hit(long? documentNumber, int pageNumber) => new(Guid.NewGuid(), Guid.NewGuid(), pageNumber, documentNumber);

  // Uploaded at noon UTC, so the day is 1 Dec 2026 in every time zone the tests run in.
  private static SearchHit FactsHit(long documentNumber, int pageNumber, string fileName, IReadOnlyList<SnippetPart>? snippet) =>
    new(Guid.NewGuid(), Guid.NewGuid(), pageNumber, documentNumber, fileName, "application/pdf", new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero), snippet);

  private static CheckBox FileTypeCheckBox(Window window, string label)
  {
    Dispatcher.UIThread.RunJobs();
    return Find<ItemsControl>(window, "FilterFileTypes").GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, label));
  }

  private static ISignInFlow SignedInFlow()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, IdToken("devuser")));
    return flow.Object;
  }

  private static IUploadSource UploadSource(string name)
  {
    Mock<IUploadSource> source = new();
    source.Setup(s => s.Name).Returns(name);
    source.Setup(s => s.Length).Returns(4);
    source.Setup(s => s.OpenReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new MemoryStream([1, 2, 3, 4]));
    return source.Object;
  }

  private static Mock<IStorageFile> StorageFile(string name, ulong size)
  {
    Mock<IStorageFile> file = new();
    file.Setup(f => f.Name).Returns(name);
    file.Setup(f => f.GetBasicPropertiesAsync()).ReturnsAsync(new StorageItemProperties(size, null, null));
    file.Setup(f => f.OpenReadAsync()).ReturnsAsync(() => new MemoryStream(new byte[size]));
    return file;
  }

  // A real drag over the middle of the window, then a drop, through the headless platform.
  private static void Drop(Window window, params IStorageItem[] items)
  {
    DataTransfer data = new();
    foreach (IStorageItem item in items)
    {
      data.Add(DataTransferItem.CreateFile(item));
    }

    Point center = new(window.Bounds.Width / 2, window.Bounds.Height / 2);
    window.DragDrop(center, RawDragEventType.DragEnter, data, DragDropEffects.Copy, RawInputModifiers.None);
    window.DragDrop(center, RawDragEventType.DragOver, data, DragDropEffects.Copy, RawInputModifiers.None);
    window.DragDrop(center, RawDragEventType.Drop, data, DragDropEffects.Copy, RawInputModifiers.None);
  }

  private static List<string?> TextsIn(Control control)
  {
    Dispatcher.UIThread.RunJobs();
    return control.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
  }

  // The upload list polls on uploadClock (a FakeTimeProvider that never moves unless given), so
  // accepted files stay "Processing..." until a test advances it.
  private static (MainWindow Window, MainWindowViewModel ViewModel) Show(
    IScriniumApiClient apiClient,
    ISignInFlow? signInFlow = null,
    IFilePicker? filePicker = null,
    TimeProvider? uploadClock = null,
    FakeTimeProvider? searchClock = null,
    IOptions<ScriniumClientOptions>? options = null)
  {
    AuthenticationService authentication = new(
      signInFlow ?? new Mock<ISignInFlow>().Object,
      new InMemoryTokenStore(TimeProvider.System),
      new Mock<ITokenClient>().Object,
      TimeProvider.System,
      NullLogger<AuthenticationService>.Instance);
    MainWindowViewModel viewModel = new(
      apiClient,
      authentication,
      options ?? ClientOptions,
      new SearchViewModel(apiClient, searchClock ?? LocalClock()),
      new UploadViewModel(apiClient, filePicker ?? new Mock<IFilePicker>().Object, uploadClock ?? new FakeTimeProvider()),
      new DocumentWorkspaceViewModel(apiClient));
    MainWindow window = new() { DataContext = viewModel };

    // WebView2 can't start on the headless platform's thread; the page areas show a placeholder.
    window.PageWebViewFactory = () => null;
    window.Show();
    Dispatcher.UIThread.RunJobs();
    return (window, viewModel);
  }

  // Crosses the area views' name scopes (UI-16); FindControl would stop at them.
  private static T Find<T>(Window window, string name)
    where T : Control =>
    NamedControlFinder.Find<T>(window, name);

  // "Page 2 of 5", read from the toolbar's page box and "/ 5" (UI-18).
  private static string ShownPage(Window window) =>
    DocumentViewModel.DescribePage(
      int.Parse(Find<TextBox>(window, "PageBox").Text ?? "0", CultureInfo.InvariantCulture) - 1,
      int.Parse(Find<TextBlock>(window, "PageCountText").Text?.TrimStart('/', ' ') ?? "0", CultureInfo.InvariantCulture));

  // A real mouse click in the middle of the control, so hit testing and IsEnabled are exercised too.
  // Pending layout runs first: a changed status text moves the button.
  private static void Click(Window window, Control control)
  {
    Dispatcher.UIThread.RunJobs();
    Point center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
      ?? throw new InvalidOperationException("The control is not in the window.");
    window.MouseDown(center, MouseButton.Left);
    window.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
  }
  // Lets the command's continuations run on the UI thread until the condition holds.
  private static async Task WaitForAsync(Func<bool> condition)
  {
    for (int i = 0; i < 100 && !condition(); i++)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Yield();
    }

    Dispatcher.UIThread.RunJobs();
    Assert.True(condition(), "The condition did not become true.");
  }

  // An unsigned, obviously synthetic ID token; only its payload is read.
  private static string IdToken(string userName)
  {
    string header = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { alg = "none" }));
    string payload = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["preferred_username"] = userName }));
    return $"{header}.{payload}.test-signature";
  }
}