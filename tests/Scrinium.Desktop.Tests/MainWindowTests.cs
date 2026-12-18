using System.Buffers.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.Tests;

public sealed class MainWindowTests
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
    apiClient.Setup(c => c.SearchAsync("invoice", 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(3, 0, 50, [Hit("Invoice-2026-01.pdf", 0), Hit(null, 0), Hit("Invoice-2026-02.pdf", 2)]));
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
      Assert.Contains("Invoice-2026-01.pdf", texts);
      Assert.Contains("(unnamed)", texts);
      Assert.Contains("Page 3", texts);
      Assert.Equal("3 of 3 shown", Find<TextBlock>(window, "ResultSummaryText").Text);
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
    apiClient.Setup(c => c.SearchAsync("tax", 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, 50, [Hit("Tax.pdf", 0)]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Click(window, Find<TextBox>(window, "SearchBox"));
      window.KeyTextInput("tax");

      window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);

      apiClient.Verify(c => c.SearchAsync("tax", 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal("1 of 1 shown", Find<TextBlock>(window, "ResultSummaryText").Text);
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
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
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
      apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), 50, It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);

      scroll.Offset = new Vector(0, scroll.Extent.Height - scroll.Viewport.Height);
      await WaitForAsync(() => viewModel.Search.Results.Count == 100);

      apiClient.Verify(c => c.SearchAsync(string.Empty, 50, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
      Assert.Equal("100 of 120 shown", Find<TextBlock>(window, "ResultSummaryText").Text);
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
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), "Invoice.pdf", "application/pdf", It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync([UploadSource("Invoice.pdf"), UploadSource("notes.docx")]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);

      Click(window, Find<Button>(window, "UploadButton"));
      await WaitForAsync(() => viewModel.Upload.Uploads.Count == 2 && !viewModel.Upload.IsUploading);

      ListBox uploads = Find<ListBox>(window, "UploadsList");
      Assert.Equal(2, uploads.ItemCount);
      List<string?> texts = TextsIn(uploads);
      Assert.Contains("Invoice.pdf", texts);
      Assert.Contains("Done", texts);
      Assert.Contains("Uploaded. It appears in search once it has been indexed.", texts);
      Assert.Contains("notes.docx", texts);
      Assert.Contains("Failed", texts);
      Assert.Contains("Scrinium accepts PDF, JPEG, PNG and TIFF files.", texts);
      Assert.False(Find<TextBlock>(window, "DropHint").IsVisible);
      picker.Verify(p => p.PickFilesAsync(It.IsAny<CancellationToken>()), Times.Once);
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
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Mock<IStorageFolder> folder = new();
      folder.Setup(f => f.Name).Returns("Scans");

      Drop(window, StorageFile("scan.png", size: 3).Object, folder.Object, StorageFile("fax.tiff", size: 5).Object);
      await WaitForAsync(() => viewModel.Upload.Uploads.Count == 2 && !viewModel.Upload.IsUploading);

      Assert.Equal(["scan.png", "fax.tiff"], viewModel.Upload.Uploads.Select(u => u.FileName));
      Assert.All(viewModel.Upload.Uploads, u => Assert.Equal(UploadState.Done, u.State));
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
  public async Task Screenshot_SearchResults_SavesPng()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(4, 0, 50, [Hit("Invoice-2026-01.pdf", 0), Hit("Invoice-2026-01.pdf", 1), Hit("Contract-Example.pdf", 0), Hit(null, 0)]));
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());
    Mock<IFilePicker> picker = new();
    picker.Setup(p => p.PickFilesAsync(It.IsAny<CancellationToken>())).ReturnsAsync([UploadSource("Scan-0001.png")]);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), picker.Object);
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      viewModel.Search.Query = "invoice";
      await viewModel.Upload.PickAndUploadCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();

      string path = ViewCapture.SavePng(window, "main-window-search-results");

      Assert.True(new FileInfo(path).Length > 0);
    }
    finally
    {
      window.Close();
    }
  }

  private static void AnswerSearches(Mock<IScriniumApiClient> apiClient, long total, int count)
  {
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((string _, int offset, int limit, CancellationToken _) => new SearchPage(
        total,
        offset,
        limit,
        Enumerable.Range(offset, (int)Math.Max(0, Math.Min(count, total - offset))).Select(i => Hit($"Bundle {i}.pdf", 0)).ToList()));
  }

  private static SearchHit Hit(string? rootName, int sequenceNumber) => new(Guid.NewGuid(), Guid.NewGuid(), sequenceNumber, rootName);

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

  private static (MainWindow Window, MainWindowViewModel ViewModel) Show(IScriniumApiClient apiClient, ISignInFlow? signInFlow = null, IFilePicker? filePicker = null)
  {
    AuthenticationService authentication = new(
      signInFlow ?? new Mock<ISignInFlow>().Object,
      new InMemoryTokenStore(TimeProvider.System),
      TimeProvider.System);
    MainWindowViewModel viewModel = new(
      apiClient,
      authentication,
      ClientOptions,
      new SearchViewModel(apiClient),
      new UploadViewModel(apiClient, filePicker ?? new Mock<IFilePicker>().Object));
    MainWindow window = new() { DataContext = viewModel };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    return (window, viewModel);
  }

  private static T Find<T>(Window window, string name)
    where T : Control =>
    window.FindControl<T>(name) ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");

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