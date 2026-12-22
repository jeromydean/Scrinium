using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public class MainWindowViewModelTests
{
  private static readonly IOptions<ScriniumClientOptions> Options =
    Microsoft.Extensions.Options.Options.Create(new ScriniumClientOptions { ApiBaseUrl = new Uri("http://api.test/") });

  [Fact]
  public void Constructor_Options_ShowsApiUrlAndCheckingText()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    Assert.Equal("http://api.test/", viewModel.ApiBaseUrl);
    Assert.Null(viewModel.Status);
    Assert.Equal("Checking the API at http://api.test/...", viewModel.StatusText);
  }

  [Theory]
  [InlineData(ApiStatus.Reachable, "API reachable at http://api.test/.")]
  [InlineData(ApiStatus.SignInRequired, "API reachable at http://api.test/ (sign-in required).")]
  [InlineData(ApiStatus.Error, "The API at http://api.test/ answered with an error.")]
  [InlineData(ApiStatus.Unreachable, "The API at http://api.test/ cannot be reached. Is it running?")]
  public async Task CheckApiCommand_ProbeResult_SetsStatusAndText(ApiStatus status, string expectedText)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.Equal(status, viewModel.Status);
    Assert.Equal(expectedText, viewModel.StatusText);
    Assert.False(viewModel.IsChecking);
  }

  [Theory]
  [InlineData(ApiStatus.Reachable, "Connected to api.test")]
  [InlineData(ApiStatus.SignInRequired, "Connected to api.test")]
  [InlineData(ApiStatus.Error, "The API at http://api.test/ answered with an error.")]
  [InlineData(ApiStatus.Unreachable, "The API at http://api.test/ cannot be reached. Is it running?")]
  public async Task ConnectionText_ProbeResult_IsTheHostWhenReachableElseTheStatus(ApiStatus status, string expected)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.Equal(expected, viewModel.ConnectionText);
    Assert.Contains(nameof(MainWindowViewModel.ConnectionText), changed);
  }

  [Fact]
  public void ConnectionText_WhileChecking_IsTheCheckingText()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    Assert.Equal("Checking the API at http://api.test/...", viewModel.ConnectionText);
  }

  [Theory]
  [InlineData("http://api.test/", "api.test")]
  [InlineData("http://localhost:5000/", "localhost:5000")]
  [InlineData("https://dms.example.org:443/api/", "dms.example.org")]
  public void ApiHost_BaseUrl_IsTheHostAndAnyOtherThanDefaultPort(string baseUrl, string expected)
  {
    Mock<IScriniumApiClient> apiClient = new();
    IOptions<ScriniumClientOptions> options = Microsoft.Extensions.Options.Options.Create(new ScriniumClientOptions { ApiBaseUrl = new Uri(baseUrl) });
    MainWindowViewModel viewModel = new(
      apiClient.Object,
      CreateAuthentication(new Mock<ISignInFlow>()),
      options,
      new SearchViewModel(apiClient.Object, TimeProvider.System),
      new UploadViewModel(apiClient.Object, new Mock<IFilePicker>().Object, TimeProvider.System),
      new DocumentWorkspaceViewModel(apiClient.Object));

    Assert.Equal(expected, viewModel.ApiHost);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void HidePlanned_FromTheOptions_IsKept(bool hidePlanned)
  {
    Mock<IScriniumApiClient> apiClient = new();
    IOptions<ScriniumClientOptions> options = Microsoft.Extensions.Options.Options.Create(new ScriniumClientOptions { HidePlanned = hidePlanned });
    MainWindowViewModel viewModel = new(
      apiClient.Object,
      CreateAuthentication(new Mock<ISignInFlow>()),
      options,
      new SearchViewModel(apiClient.Object, TimeProvider.System),
      new UploadViewModel(apiClient.Object, new Mock<IFilePicker>().Object, TimeProvider.System),
      new DocumentWorkspaceViewModel(apiClient.Object));

    Assert.Equal(hidePlanned, viewModel.HidePlanned);
  }

  [Fact]
  public void HidePlanned_DefaultOptions_IsOff()
  {
    Assert.False(new ScriniumClientOptions().HidePlanned);
  }

  [Fact]
  public async Task CheckApiCommand_WhileProbing_IsCheckingAndStatusCleared()
  {
    TaskCompletionSource<ApiStatus> probe = new();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Unreachable)
      .Returns(probe.Task);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());
    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Task running = viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsChecking);
    Assert.Null(viewModel.Status);
    probe.SetResult(ApiStatus.SignInRequired);
    await running;
    Assert.False(viewModel.IsChecking);
    Assert.Equal(ApiStatus.SignInRequired, viewModel.Status);
  }

  [Fact]
  public async Task CheckApiCommand_StatusChanges_RaisesStatusTextChanged()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.Contains(nameof(MainWindowViewModel.StatusText), changed);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    IScriniumApiClient api = new Mock<IScriniumApiClient>().Object;
    AuthenticationService auth = CreateAuthentication(new Mock<ISignInFlow>());
    SearchViewModel search = new(api, TimeProvider.System);
    UploadViewModel upload = new(api, new Mock<IFilePicker>().Object, TimeProvider.System);
    DocumentWorkspaceViewModel documents = new(api);
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(null!, auth, Options, search, upload, documents)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, null!, Options, search, upload, documents)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, null!, search, upload, documents)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, null!, upload, documents)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, null!, documents)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, null!)); // null! tests the guard.
  }

  [Fact]
  public async Task OpenResultCommand_SignedIn_OpensAndActivatesATabAtTheResultsSheet()
  {
    Guid bundleId = Guid.NewGuid();
    Guid childId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1), new BundleSheet(childId, 2)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);

    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Page 2", childId, bundleId));

    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Same(document, viewModel.Documents.ActiveDocument);
    Assert.Equal(bundleId, document.BundleId);
    Assert.Equal("Document 10423", document.Title);
    Assert.Equal("Page 2 of 2", document.PageLabel);
  }

  [Fact]
  public async Task OpenMatchingPageCommand_PageNumberClicked_OpensThatPageWithFindFilledFromTheSearch()
  {
    Guid bundleId = Guid.NewGuid();
    Guid childId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1), new BundleSheet(childId, 2)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    SearchHit hit = new(bundleId, bundleId, 1, 10423, MatchingPages: [new MatchingPage(childId, 2)], MatchingPageCount: 1);
    apiClient.Setup(c => c.FindInDocumentAsync("harbor", 10423, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, 1, [hit]));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);

    // After CreateViewModel, whose own search answer would otherwise win.
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, 50, [hit]));
    viewModel.Search.Query = "harbor";
    await viewModel.Search.SearchCommand.ExecuteAsync(null);
    MatchingPageLink link = Assert.Single(viewModel.Search.Results[0].MatchingPageLinks);

    await viewModel.OpenMatchingPageCommand.ExecuteAsync(link);

    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Same(document, viewModel.Documents.ActiveDocument);
    Assert.Equal("Page 2 of 2", document.PageLabel);
    Assert.Equal("harbor", document.FindText);
    Assert.Equal("1 of 1", document.FindStatus);
  }

  [Fact]
  public async Task OpenMatchingPageCommand_SignedOutOrNoLink_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.OpenMatchingPageCommand.ExecuteAsync(new MatchingPageLink(Guid.NewGuid(), Guid.NewGuid(), 2, string.Empty));
    await viewModel.OpenMatchingPageCommand.ExecuteAsync(null);

    Assert.Empty(viewModel.Documents.Documents);
  }

  [Fact]
  public async Task OpenResultCommand_SignedOutOrNoItem_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Page 1", Guid.NewGuid(), Guid.NewGuid()));
    await viewModel.OpenResultCommand.ExecuteAsync(null);

    Assert.Empty(viewModel.Documents.Documents);
    Assert.True(viewModel.Documents.IsSearchActive);
    apiClient.Verify(c => c.GetBundleSheetsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task OpenPreviewCommand_PreviewFlippedToAnotherPage_OpensATabAtThatPage()
  {
    Guid bundleId = Guid.NewGuid();
    Guid childId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1), new BundleSheet(childId, 2)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.Search.Preview.ShowAsync(new SearchResultItem("Document 10423", "Page 1", bundleId, bundleId));
    await viewModel.Search.Preview.NextCommand.ExecuteAsync(null);

    await viewModel.OpenPreviewCommand.ExecuteAsync(null);

    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Same(document, viewModel.Documents.ActiveDocument);
    Assert.Equal("Page 2 of 2", document.PageLabel);
  }

  // UI-19: Open beside and New window ask the dock for their placement.
  [Fact]
  public async Task OpenResultBesideCommand_SignedIn_OpensTheResultBeside()
  {
    Guid bundleId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    List<DocumentPlacement> placements = [];
    viewModel.Documents.PlacementRequested += (_, e) => placements.Add(e.Placement);

    await viewModel.OpenResultBesideCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Page 1", bundleId, bundleId));
    await viewModel.OpenResultBesideCommand.ExecuteAsync(null);

    Assert.Equal([DocumentPlacement.Beside], placements);
    Assert.Same(Assert.Single(viewModel.Documents.Documents), viewModel.Documents.ActiveDocument);
  }

  [Fact]
  public async Task OpenResultBesideCommand_SignedOut_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.OpenResultBesideCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Page 1", Guid.NewGuid(), Guid.NewGuid()));

    Assert.Empty(viewModel.Documents.Documents);
  }

  [Fact]
  public async Task OpenPreviewBesideAndInNewWindow_Previewed_OpenWithTheirPlacementsAtThePreviewsPage()
  {
    Guid bundleId = Guid.NewGuid();
    Guid childId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1), new BundleSheet(childId, 2)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.Search.Preview.ShowAsync(new SearchResultItem("Document 10423", "Page 1", bundleId, bundleId));
    await viewModel.Search.Preview.NextCommand.ExecuteAsync(null);
    List<DocumentPlacement> placements = [];
    viewModel.Documents.PlacementRequested += (_, e) => placements.Add(e.Placement);

    await viewModel.OpenPreviewBesideCommand.ExecuteAsync(null);
    await viewModel.OpenPreviewInNewWindowCommand.ExecuteAsync(null);

    Assert.Equal([DocumentPlacement.Beside, DocumentPlacement.NewWindow], placements);
    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Equal("Page 2 of 2", document.PageLabel);
  }

  // UI-19: a narrow search shows the selected result in the beside pane.
  [Theory]
  [InlineData(true, true, true)]
  [InlineData(true, false, false)]
  [InlineData(false, true, false)]
  public async Task SelectedResult_NarrowSearch_ShowsItBesideOnlyWhileThereIsABesidePane(bool narrow, bool besidePane, bool expectShownBeside)
  {
    Guid bundleId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.IsSearchNarrow = narrow;
    viewModel.Documents.HasBesidePane = besidePane;

    viewModel.Search.SelectedResult = new SearchResultItem("Document 10423", "Page 1", bundleId, bundleId);

    Assert.Equal(expectShownBeside, viewModel.Documents.Documents.Count == 1);
    Assert.True(viewModel.Documents.IsSearchActive);
    Assert.Equal(!narrow, viewModel.Search.Preview.IsOpen);
    Assert.Equal(narrow, viewModel.Search.IsPreviewSuppressed);
  }

  [Fact]
  public async Task OpenPreviewCommand_NothingPreviewed_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);

    await viewModel.OpenPreviewCommand.ExecuteAsync(null);

    Assert.Empty(viewModel.Documents.Documents);
    apiClient.Verify(c => c.GetBundleSheetsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SignOutCommand_DocumentsOpen_ClosesThemAll()
  {
    Guid bundleId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Page 1", bundleId, bundleId));
    Assert.Single(viewModel.Documents.Documents);

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.Empty(viewModel.Documents.Documents);
    Assert.True(viewModel.Documents.IsSearchActive);
  }

  [Fact]
  public async Task SignInCommand_Succeeds_RunsOneEmptySearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Mock<ISignInFlow> flow = SignedInFlow();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);
    viewModel.Search.Query = "left over";

    await viewModel.SignInCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(string.Empty, It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), 0, SearchViewModel.PageSize, It.IsAny<CancellationToken>()), Times.Once);
    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal("Document 7", Assert.Single(viewModel.Search.Results).Title);
  }

  [Fact]
  public async Task SignInCommand_Fails_RunsNoSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new SignInException("Keycloak can't be reached."));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    apiClient.Verify(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SignOutCommand_AfterASearch_ClearsTheResultsAndKeepsTheUploads()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    apiClient.Setup(c => c.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadStatus(UploadProcessingState.Processing, null));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.Upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new InMemoryUploadSource("a.pdf", [1]) });
    viewModel.Search.Query = "tax";

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.Empty(viewModel.Search.Results);
    Assert.Equal(string.Empty, viewModel.Search.Query);
    Assert.Null(viewModel.Search.ResultSummary);
    Assert.Single(viewModel.Upload.Uploads);
  }

  [Fact]
  public async Task SignOutCommand_FileStillProcessing_StopsPollingIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadAccepted(Guid.NewGuid(), Guid.NewGuid(), 1));
    apiClient.Setup(c => c.GetUploadStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadStatus(UploadProcessingState.Processing, null));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.Upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new InMemoryUploadSource("a.pdf", [1]) });
    UploadItem item = Assert.Single(viewModel.Upload.Uploads);
    Assert.Equal(UploadState.Processing, item.State);

    await viewModel.SignOutCommand.ExecuteAsync(null);
    // The cancelled delay finishes on the thread pool.
    for (int i = 0; i < 10_000 && item.State == UploadState.Processing; i++)
    {
      await Task.Yield();
    }

    Assert.Equal((UploadState.Done, UploadViewModel.PollingStoppedMessage), (item.State, item.Message));
  }

  [Fact]
  public async Task CanUseDocuments_SignInAndOut_FollowsIsSignedIn()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
    Assert.False(viewModel.CanUseDocuments);

    await viewModel.SignInCommand.ExecuteAsync(null);
    Assert.True(viewModel.CanUseDocuments);

    await viewModel.SignOutCommand.ExecuteAsync(null);
    Assert.False(viewModel.CanUseDocuments);
    Assert.Equal(2, changed.Count(n => n == nameof(MainWindowViewModel.CanUseDocuments)));
  }
  [Fact]
  public void Constructor_NobodySignedIn_IsSignedOut()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    Assert.False(viewModel.IsSignedIn);
    Assert.True(viewModel.IsSignedOut);
    Assert.Null(viewModel.SignedInAs);
    Assert.Null(viewModel.SignInError);
  }

  [Fact]
  public async Task SignInCommand_Succeeds_ShowsUserAndChecksTheApiAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", TimeSpan.FromHours(1), TestTokens.IdToken("devuser")));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsSignedIn);
    Assert.False(viewModel.IsSignedOut);
    Assert.Equal("Signed in as devuser", viewModel.SignedInAs);
    Assert.Equal(ApiStatus.Reachable, viewModel.Status);
    apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task SignInCommand_NoUserName_ShowsSignedIn()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SignInResult("access-123", null, null));
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.Equal("Signed in", viewModel.SignedInAs);
  }

  [Fact]
  public async Task SignInCommand_Fails_SetsSignInErrorAndStaysSignedOut()
  {
    Mock<IScriniumApiClient> apiClient = new();
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new SignInException("Keycloak can't be reached."));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.Equal("Keycloak can't be reached.", viewModel.SignInError);
    Assert.True(viewModel.HasSignInError);
    Assert.False(viewModel.IsSignedIn);
    Assert.False(viewModel.IsSigningIn);
    apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task SignInCommand_DialogClosed_NoErrorAndStaysSignedOut()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.Null(viewModel.SignInError);
    Assert.False(viewModel.IsSignedIn);
    Assert.False(viewModel.IsSigningIn);
  }

  [Fact]
  public async Task SignInCommand_AfterAFailure_ClearsTheOldError()
  {
    TaskCompletionSource<SignInResult> second = new();
    Mock<ISignInFlow> flow = new();
    flow.SetupSequence(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ThrowsAsync(new SignInException("Sign-in failed: access_denied"))
      .Returns(second.Task);
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), flow);
    await viewModel.SignInCommand.ExecuteAsync(null);

    Task running = viewModel.SignInCommand.ExecuteAsync(null);

    Assert.Null(viewModel.SignInError);
    second.SetResult(new SignInResult("access-123", null, null));
    await running;
  }

  [Fact]
  public async Task SignInCommand_WhilePending_IsSigningInAndCannotRunAgain()
  {
    TaskCompletionSource<SignInResult> pending = new();
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>())).Returns(pending.Task);
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), flow);

    Task running = viewModel.SignInCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsSigningIn);
    Assert.False(viewModel.SignInCommand.CanExecute(null));
    pending.SetResult(new SignInResult("access-123", null, null));
    await running;
    Assert.False(viewModel.IsSigningIn);
    Assert.True(viewModel.SignInCommand.CanExecute(null));
  }

  [Fact]
  public async Task SignOutCommand_SignedIn_ClearsStateAndChecksTheApiAgain()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Reachable)
      .ReturnsAsync(ApiStatus.SignInRequired);
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", null, TestTokens.IdToken("devuser")));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);
    await viewModel.SignInCommand.ExecuteAsync(null);

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.False(viewModel.IsSignedIn);
    Assert.Null(viewModel.SignedInAs);
    Assert.Equal(ApiStatus.SignInRequired, viewModel.Status);
    apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task SessionEnded_SignedIn_ShowsTheMessageSignsOutClosesTheDocumentsAndChecksTheApiAgain()
  {
    // No UI context: the view model then handles the event on the raising thread.
    SynchronizationContext.SetSynchronizationContext(null);
    FakeTimeProvider time = new();
    Mock<ITokenClient> tokenClient = new();
    tokenClient.Setup(c => c.RefreshAsync("refresh-1", It.IsAny<CancellationToken>())).ReturnsAsync(TokenRefreshResult.SessionEnded("invalid_grant"));
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-1", TimeSpan.FromMinutes(5), TestTokens.IdToken("devuser"), "refresh-1"));
    AuthenticationService auth = CreateAuthentication(flow, tokenClient, time);
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.SetupSequence(c => c.ProbeAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(ApiStatus.Reachable)
      .ReturnsAsync(ApiStatus.SignInRequired);
    Guid bundleId = Guid.NewGuid();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, auth);
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Page 1", bundleId, bundleId));
    time.Advance(TimeSpan.FromMinutes(10));

    // An API call needs the token; Keycloak refuses to renew it.
    await auth.GetAccessTokenAsync(TestContext.Current.CancellationToken);

    Assert.False(viewModel.IsSignedIn);
    Assert.Empty(viewModel.Documents.Documents);
    Assert.Null(viewModel.SignedInAs);
    Assert.Equal(MainWindowViewModel.SessionEndedMessage, viewModel.SignInError);
    Assert.True(viewModel.HasSignInError);
    Assert.Equal(ApiStatus.SignInRequired, viewModel.Status);
    apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
  }

  [Fact]
  public async Task SignOutCommand_RevocationPending_ShowsSignedOutAtOnce()
  {
    TaskCompletionSource<bool> revocation = new();
    Mock<ITokenClient> tokenClient = new();
    tokenClient.Setup(c => c.RevokeAsync("refresh-1", It.IsAny<CancellationToken>())).Returns(revocation.Task);
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-1", TimeSpan.FromHours(1), TestTokens.IdToken("devuser"), "refresh-1"));
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, CreateAuthentication(flow, tokenClient, new FakeTimeProvider()));
    await viewModel.SignInCommand.ExecuteAsync(null);

    Task signingOut = viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.False(viewModel.IsSignedIn);
    Assert.Null(viewModel.SignedInAs);
    Assert.False(signingOut.IsCompleted);
    revocation.SetResult(true);
    await signingOut;
    tokenClient.Verify(c => c.RevokeAsync("refresh-1", It.IsAny<CancellationToken>()), Times.Once);
  }

  [Theory]
  [InlineData(ApiStatus.Reachable, true, false)]
  [InlineData(ApiStatus.SignInRequired, true, false)]
  [InlineData(ApiStatus.Error, false, true)]
  [InlineData(ApiStatus.Unreachable, false, true)]
  public async Task CheckApiCommand_ProbeResult_SetsReachableAndProblemFlags(ApiStatus status, bool reachable, bool problem)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(status);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.Equal(reachable, viewModel.IsApiReachable);
    Assert.Equal(problem, viewModel.HasApiProblem);
  }

  [Fact]
  public void Constructor_BeforeTheFirstCheck_IsNeitherReachableNorAProblem()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    Assert.False(viewModel.IsApiReachable);
    Assert.False(viewModel.HasApiProblem);
  }

  [Fact]
  public async Task CheckApiCommand_StatusChanges_RaisesTheFlagsChanged()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Unreachable);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    await viewModel.CheckApiCommand.ExecuteAsync(null);

    Assert.Contains(nameof(MainWindowViewModel.IsApiReachable), changed);
    Assert.Contains(nameof(MainWindowViewModel.HasApiProblem), changed);
  }

  [Theory]
  [InlineData("devuser", "D")]
  [InlineData("jane.doe", "JD")]
  [InlineData("Jane Mary Doe", "JM")]
  [InlineData("j-doe", "JD")]
  [InlineData("x", "X")]
  [InlineData("  ", "?")]
  [InlineData("._-", "?")]
  [InlineData(null, "?")]
  public void Initials_UserName_ReturnsTheAvatarLetters(string? userName, string expected)
  {
    Assert.Equal(expected, MainWindowViewModel.Initials(userName));
  }

  [Fact]
  public async Task SignInThenSignOut_UserInitials_FollowTheUser()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApiStatus.Reachable);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    Assert.Null(viewModel.UserInitials);

    await viewModel.SignInCommand.ExecuteAsync(null);
    Assert.Equal("D", viewModel.UserInitials);

    await viewModel.SignOutCommand.ExecuteAsync(null);
    Assert.Null(viewModel.UserInitials);
  }

  private static AuthenticationService CreateAuthentication(Mock<ISignInFlow> flow) =>
    CreateAuthentication(flow, new Mock<ITokenClient>(), new FakeTimeProvider());

  private static AuthenticationService CreateAuthentication(Mock<ISignInFlow> flow, Mock<ITokenClient> tokenClient, FakeTimeProvider time) =>
    new(flow.Object, new InMemoryTokenStore(time), tokenClient.Object, time, NullLogger<AuthenticationService>.Instance);

  private static Mock<ISignInFlow> SignedInFlow()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", null, TestTokens.IdToken("devuser")));
    return flow;
  }

  // Searches answer one hit unless a test sets them up after creating the view model.
  private static MainWindowViewModel CreateViewModel(Mock<IScriniumApiClient> apiClient, Mock<ISignInFlow> flow) =>
    CreateViewModel(apiClient, CreateAuthentication(flow));

  private static MainWindowViewModel CreateViewModel(Mock<IScriniumApiClient> apiClient, AuthenticationService authentication)
  {
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, SearchViewModel.PageSize, [new SearchHit(Guid.NewGuid(), Guid.NewGuid(), 1, 7)]));
    return new(
      apiClient.Object,
      authentication,
      Options,
      new SearchViewModel(apiClient.Object, TimeProvider.System),
      new UploadViewModel(apiClient.Object, new Mock<IFilePicker>().Object, TimeProvider.System),
      new DocumentWorkspaceViewModel(apiClient.Object));
  }
}