using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Help;
using Scrinium.Client.Metadata;
using Scrinium.Client.Preferences;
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
    MainWindowViewModel viewModel = CreateViewModel(apiClient, CreateAuthentication(new Mock<ISignInFlow>()), options);

    Assert.Equal(expected, viewModel.ApiHost);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void HidePlanned_FromTheOptions_IsKept(bool hidePlanned)
  {
    Mock<IScriniumApiClient> apiClient = new();
    IOptions<ScriniumClientOptions> options = Microsoft.Extensions.Options.Options.Create(new ScriniumClientOptions { HidePlanned = hidePlanned });
    MainWindowViewModel viewModel = CreateViewModel(apiClient, CreateAuthentication(new Mock<ISignInFlow>()), options);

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
  public async Task CheckApiCommand_AgainWhileProbing_KeepsTheNewestAnswerQuietly()
  {
    // A session that ends runs the command from code, even while an earlier check is still waiting.
    TaskCompletionSource<ApiStatus> first = new();
    TaskCompletionSource<ApiStatus> second = new();
    Queue<Task<ApiStatus>> answers = new([first.Task, second.Task]);
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ProbeAsync(It.IsAny<CancellationToken>())).Returns((CancellationToken ct) => answers.Dequeue().WaitAsync(ct));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());
    Task firstRun = viewModel.CheckApiCommand.ExecuteAsync(null);

    Task secondRun = viewModel.CheckApiCommand.ExecuteAsync(null);
    first.SetResult(ApiStatus.Unreachable);
    Exception? failure = await Record.ExceptionAsync(() => firstRun.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

    Assert.Null(failure);
    Assert.True(viewModel.IsChecking);
    Assert.Null(viewModel.Status);
    second.SetResult(ApiStatus.SignInRequired);
    await secondRun;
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
    SearchViewModel search = new(api, TimeProvider.System, new MetadataLists(api, TimeProvider.System), TestPreferences.Service());
    UploadViewModel upload = new(api, new Mock<IFilePicker>().Object, TimeProvider.System, new UploadChoiceViewModel(api, new MetadataLists(api, TimeProvider.System)));
    DocumentWorkspaceViewModel documents = new(api, TestPreferences.Service());
    SystemStatusViewModel status = new(api, auth, TimeProvider.System);
    ProcessingViewModel processing = new(api, auth, upload, TimeProvider.System);
    MetadataLists lists = new(api, TimeProvider.System);
    HomeViewModel home = new(api, auth, lists, TimeProvider.System);
    SettingsViewModel settings = new(new SystemHealthViewModel(api, TimeProvider.System), new SearchIndexViewModel(api, TimeProvider.System), new TagListViewModel(api, lists, TimeProvider.System), new DocumentTypeListViewModel(api, lists, TimeProvider.System), new AccessTagListViewModel(api, lists, TimeProvider.System), new StatusListViewModel(api, lists, TimeProvider.System));
    HelpViewModel help = Help();
    LocalPreferencesService prefs = TestPreferences.Service();
    PreferencesViewModel screen = new(prefs, Options);
    AccountViewModel account = new(api, auth, TimeProvider.System);
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(null!, auth, Options, search, upload, documents, home, status, processing, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, null!, Options, search, upload, documents, home, status, processing, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, null!, search, upload, documents, home, status, processing, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, null!, upload, documents, home, status, processing, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, null!, documents, home, status, processing, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, null!, home, status, processing, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, documents, null!, status, processing, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, documents, home, null!, processing, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, documents, home, status, null!, settings, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, documents, home, status, processing, null!, help, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, documents, home, status, processing, settings, null!, prefs, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, documents, home, status, processing, settings, help, null!, screen, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, documents, home, status, processing, settings, help, prefs, null!, account)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new MainWindowViewModel(api, auth, Options, search, upload, documents, home, status, processing, settings, help, prefs, screen, null!)); // null! tests the guard.
  }

  [Fact]
  public void Constructor_ProcessingOverOtherUploads_ThrowsArgumentException()
  {
    IScriniumApiClient api = new Mock<IScriniumApiClient>().Object;
    AuthenticationService auth = CreateAuthentication(new Mock<ISignInFlow>());
    UploadViewModel upload = new(api, new Mock<IFilePicker>().Object, TimeProvider.System, new UploadChoiceViewModel(api, new MetadataLists(api, TimeProvider.System)));
    ProcessingViewModel processing = new(api, auth, new UploadViewModel(api, new Mock<IFilePicker>().Object, TimeProvider.System, new UploadChoiceViewModel(api, new MetadataLists(api, TimeProvider.System))), TimeProvider.System);

    Assert.Throws<ArgumentException>(() => new MainWindowViewModel(
      api, auth, Options, new SearchViewModel(api, TimeProvider.System, new MetadataLists(api, TimeProvider.System), TestPreferences.Service()), upload, new DocumentWorkspaceViewModel(api, TestPreferences.Service()), new HomeViewModel(api, auth, new MetadataLists(api, TimeProvider.System), TimeProvider.System), new SystemStatusViewModel(api, auth, TimeProvider.System), processing,
      new SettingsViewModel(new SystemHealthViewModel(api, TimeProvider.System), new SearchIndexViewModel(api, TimeProvider.System), new TagListViewModel(api, new MetadataLists(api, TimeProvider.System), TimeProvider.System), new DocumentTypeListViewModel(api, new MetadataLists(api, TimeProvider.System), TimeProvider.System), new AccessTagListViewModel(api, new MetadataLists(api, TimeProvider.System), TimeProvider.System), new StatusListViewModel(api, new MetadataLists(api, TimeProvider.System), TimeProvider.System)), Help(),
      TestPreferences.Service(), new PreferencesViewModel(TestPreferences.Service(), Options), new AccountViewModel(api, auth, TimeProvider.System)));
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

    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Sheet 2", childId, bundleId));

    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Same(document, viewModel.Documents.ActiveDocument);
    Assert.Equal(bundleId, document.BundleId);
    Assert.Equal("Document 10423", document.Title);
    Assert.Equal("Sheet 2 of 2", document.PageLabel);
  }

  [Fact]
  public async Task InspectorTagChip_Clicked_ShowsSearchFilteredByTheTag()
  {
    Guid bundleId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10423, [new BundleSheet(bundleId, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Sheet 1", bundleId, bundleId));
    PropertyTagItem tag = new(Guid.NewGuid(), "Finance", TagPalette.Find("teal"), CanRemove: true);

    viewModel.Documents.Documents[0].Inspector.FilterByCommand.Execute(tag.Chip.Link);
    await viewModel.PendingFilterSearch;

    Assert.True(viewModel.Documents.IsSearchActive);
    Assert.Equal(AppArea.Search, viewModel.ActiveArea);
    apiClient.Verify(
      c => c.SearchAsync(It.IsAny<string>(), It.Is<SearchFilters>(f => f.TagIds.SequenceEqual(new[] { tag.Id })), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
      Times.Once);
    Assert.Equal("Tags: Finance", viewModel.Search.QuickFilters.Tags.Text);
    Assert.Empty(viewModel.Search.FilterChips);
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
    Assert.Equal("Sheet 2 of 2", document.PageLabel);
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
  public async Task OpenSimilarCommand_SignedIn_OpensAtTheSimilarPageWithFindEmpty()
  {
    Guid bundleId = Guid.NewGuid();
    Guid childId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(bundleId, 10500, [new BundleSheet(bundleId, 1), new BundleSheet(childId, 2)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.Search.Query = "harbor";
    await viewModel.Search.SearchCommand.ExecuteAsync(null);

    await viewModel.OpenSimilarCommand.ExecuteAsync(new SearchResultItem("Document 10500", "Sheet 2", childId, bundleId));

    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Same(document, viewModel.Documents.ActiveDocument);
    Assert.Equal("Sheet 2 of 2", document.PageLabel);
    Assert.True(string.IsNullOrEmpty(document.FindText));
  }

  [Fact]
  public async Task OpenSimilarCommand_SignedOutOrNoItem_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.OpenSimilarCommand.ExecuteAsync(new SearchResultItem("Document 10500", "Sheet 1", Guid.NewGuid(), Guid.NewGuid()));
    await viewModel.OpenSimilarCommand.ExecuteAsync(null);

    Assert.Empty(viewModel.Documents.Documents);
  }

  [Fact]
  public async Task OpenResultCommand_SignedOutOrNoItem_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Sheet 1", Guid.NewGuid(), Guid.NewGuid()));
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
    await viewModel.Search.Preview.ShowAsync(new SearchResultItem("Document 10423", "Sheet 1", bundleId, bundleId));
    await viewModel.Search.Preview.NextCommand.ExecuteAsync(null);

    await viewModel.OpenPreviewCommand.ExecuteAsync(null);

    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Same(document, viewModel.Documents.ActiveDocument);
    Assert.Equal("Sheet 2 of 2", document.PageLabel);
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

    await viewModel.OpenResultBesideCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Sheet 1", bundleId, bundleId));
    await viewModel.OpenResultBesideCommand.ExecuteAsync(null);

    Assert.Equal([DocumentPlacement.Beside], placements);
    Assert.Same(Assert.Single(viewModel.Documents.Documents), viewModel.Documents.ActiveDocument);
  }

  [Fact]
  public async Task OpenResultBesideCommand_SignedOut_DoesNothing()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, new Mock<ISignInFlow>());

    await viewModel.OpenResultBesideCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Sheet 1", Guid.NewGuid(), Guid.NewGuid()));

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
    await viewModel.Search.Preview.ShowAsync(new SearchResultItem("Document 10423", "Sheet 1", bundleId, bundleId));
    await viewModel.Search.Preview.NextCommand.ExecuteAsync(null);
    List<DocumentPlacement> placements = [];
    viewModel.Documents.PlacementRequested += (_, e) => placements.Add(e.Placement);

    await viewModel.OpenPreviewBesideCommand.ExecuteAsync(null);
    await viewModel.OpenPreviewInNewWindowCommand.ExecuteAsync(null);

    Assert.Equal([DocumentPlacement.Beside, DocumentPlacement.NewWindow], placements);
    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Equal("Sheet 2 of 2", document.PageLabel);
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

    viewModel.Search.SelectedResult = new SearchResultItem("Document 10423", "Sheet 1", bundleId, bundleId);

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
    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Sheet 1", bundleId, bundleId));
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
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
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
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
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
      .ReturnsAsync(new SignInResult("access-123", TimeSpan.FromHours(1), TestTokens.IdToken("user")));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, flow);

    await viewModel.SignInCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsSignedIn);
    Assert.False(viewModel.IsSignedOut);
    Assert.Equal("user", viewModel.SignedInAs);
    Assert.Equal(ApiStatus.Reachable, viewModel.Status);
    apiClient.Verify(c => c.ProbeAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task AccountLoad_NewPermissions_UpdatesTheProfileAndTheAdminRail()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    Assert.False(viewModel.CanUseAdmin);
    UserProfile manager = TestProfiles.With("Admin", UserProfile.MetadataManage);
    apiClient.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(manager);

    await viewModel.Account.LoadCommand.ExecuteAsync(null);

    Assert.Same(manager, viewModel.Profile);
    Assert.True(viewModel.CanUseAdmin);
  }

  [Fact]
  public async Task AccountLoad_Fails_KeepsTheProfileAndTheAdminRail()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.MetadataManage);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    apiClient.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("not now"));

    await viewModel.Account.LoadCommand.ExecuteAsync(null);

    Assert.NotNull(viewModel.Profile);
    Assert.True(viewModel.CanUseAdmin);
    Assert.True(viewModel.Account.HasError);
  }

  [Fact]
  public async Task AccountLoad_SamePermissions_KeepsTheProblemsBadge()
  {
    MainWindowViewModel viewModel = CreateViewModel(AdminApi(UserProfile.SystemHealth), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.SystemStatus.WarningProblems == 1);
    List<int> counts = [];
    viewModel.SystemStatus.PropertyChanged += (_, _) => counts.Add(viewModel.SystemStatus.WarningProblems);

    await viewModel.Account.LoadCommand.ExecuteAsync(null);

    Assert.DoesNotContain(0, counts);
    Assert.Equal(1, viewModel.SystemStatus.WarningProblems);
  }

  [Fact]
  public async Task SignOutCommand_ProfileKnown_ClearsTheAccount()
  {
    MainWindowViewModel viewModel = CreateViewModel(AdminApi(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    Assert.True(viewModel.Account.HasProfile);
    int cleared = 0;
    viewModel.Account.Cleared += (_, _) => cleared++;

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.False(viewModel.Account.HasProfile);
    Assert.Equal(1, cleared);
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
      .ReturnsAsync(new SignInResult("access-123", null, TestTokens.IdToken("user")));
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
      .ReturnsAsync(new SignInResult("access-1", TimeSpan.FromMinutes(5), TestTokens.IdToken("user"), "refresh-1"));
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
    await viewModel.OpenResultCommand.ExecuteAsync(new SearchResultItem("Document 10423", "Sheet 1", bundleId, bundleId));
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
  public async Task SignOutCommand_AgainWhileRevocationPending_FinishesBothQuietly()
  {
    // Signed in again before the first revocation answered, then signed out again: the menu runs the command from code.
    TaskCompletionSource<bool> revocation = new();
    Mock<ITokenClient> tokenClient = new();
    tokenClient.Setup(c => c.RevokeAsync("refresh-1", It.IsAny<CancellationToken>())).Returns((string _, CancellationToken ct) => revocation.Task.WaitAsync(ct));
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-1", TimeSpan.FromHours(1), TestTokens.IdToken("user"), "refresh-1"));
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), CreateAuthentication(flow, tokenClient, new FakeTimeProvider()));
    await viewModel.SignInCommand.ExecuteAsync(null);
    Task firstSignOut = viewModel.SignOutCommand.ExecuteAsync(null);
    await viewModel.SignInCommand.ExecuteAsync(null);

    Task secondSignOut = viewModel.SignOutCommand.ExecuteAsync(null);
    revocation.SetResult(true);
    Exception? failure = await Record.ExceptionAsync(() => Task.WhenAll(firstSignOut, secondSignOut).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

    Assert.Null(failure);
    Assert.False(viewModel.IsSignedIn);
  }

  [Fact]
  public async Task SignOutCommand_RevocationPending_ShowsSignedOutAtOnce()
  {
    TaskCompletionSource<bool> revocation = new();
    Mock<ITokenClient> tokenClient = new();
    tokenClient.Setup(c => c.RevokeAsync("refresh-1", It.IsAny<CancellationToken>())).Returns(revocation.Task);
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-1", TimeSpan.FromHours(1), TestTokens.IdToken("user"), "refresh-1"));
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
  [InlineData("user", "U")]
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
    Assert.Equal("U", viewModel.UserInitials);

    await viewModel.SignOutCommand.ExecuteAsync(null);
    Assert.Null(viewModel.UserInitials);
  }

  [Fact]
  public async Task SignInCommand_Succeeds_StartsTheIndexStatus()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new IndexStatus(3, 0, false));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    Assert.False(viewModel.SystemStatus.IsIndexStatusVisible);

    await viewModel.SignInCommand.ExecuteAsync(null);

    await WaitUntilAsync(() => viewModel.SystemStatus.IsIndexing);
    Assert.Equal("Indexing 3 changes", viewModel.SystemStatus.IndexText);
  }

  [Fact]
  public async Task SignOutCommand_AfterSignIn_HidesTheIndexStatus()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new IndexStatus(0, 0, true));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.SystemStatus.IsIndexStatusVisible);

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.False(viewModel.SystemStatus.IsIndexStatusVisible);
    Assert.False(viewModel.SystemStatus.IsSessionTimerVisible);
  }

  [Fact]
  public async Task UploadFinished_SignedIn_AsksForTheIndexStatusAgain()
  {
    Guid jobId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new IndexStatus(0, 0, true));
    apiClient.Setup(c => c.UploadAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<UploadChoice>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadAccepted(jobId, Guid.NewGuid(), 10423));
    apiClient.Setup(c => c.GetUploadStatusAsync(jobId, It.IsAny<CancellationToken>())).ReturnsAsync(new UploadStatus(UploadProcessingState.Ready, null));
    FakeTimeProvider uploadClock = new();
    AuthenticationService authentication = CreateAuthentication(SignedInFlow());
    MainWindowViewModel viewModel = CreateViewModel(apiClient, authentication, new UploadViewModel(apiClient.Object, new Mock<IFilePicker>().Object, uploadClock, new UploadChoiceViewModel(apiClient.Object, new MetadataLists(apiClient.Object, TimeProvider.System))));
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.SystemStatus.IsIndexStatusVisible);
    apiClient.Setup(c => c.GetIndexStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new IndexStatus(5, 0, false));

    await viewModel.Upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new InMemoryUploadSource("a.pdf", [0x25, 0x50, 0x44, 0x46]) });
    uploadClock.Advance(UploadViewModel.FastPollInterval);

    await WaitUntilAsync(() => viewModel.SystemStatus.IsIndexing);
  }

  [Fact]
  public async Task Profile_SystemHealth_EnablesTheAdminRailAndTheBadge()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());

    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.CanUseAdmin);

    Assert.Equal((true, false), (viewModel.CanUseAdmin, viewModel.CanMaintainSystem));
    await WaitUntilAsync(() => viewModel.SystemStatus.IsHealthBadgeVisible);
    Assert.Equal("1 problem", viewModel.SystemStatus.HealthBadgeText);
  }

  [Fact]
  public async Task Profile_NoSystemHealth_CannotUseAdminAndSettingsWontOpen()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.Profile is not null);

    viewModel.ShowSettingsCommand.Execute(null);

    Assert.Equal((false, AppArea.Search), (viewModel.CanUseAdmin, viewModel.ActiveArea));
    apiClient.Verify(c => c.GetHealthSummaryAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task Profile_MetadataManageOnly_OpensSettingsAtTagsWithoutTheHealthBadge()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.MetadataManage);
    apiClient.Setup(c => c.GetAdminListAsync(MetadataListKind.Tags, It.IsAny<CancellationToken>())).ReturnsAsync([]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.CanUseAdmin);

    viewModel.ShowSettingsCommand.Execute(null);
    viewModel.ShowSystemStatusCommand.Execute(null);
    await viewModel.Settings.Tags.PendingLoad;

    Assert.Equal((true, false, true), (viewModel.CanManageMetadata, viewModel.CanViewSystemHealth, viewModel.Settings.IsTagsSelected));
    Assert.Equal((AppArea.Settings, true, false), (viewModel.ActiveArea, viewModel.Settings.Tags.IsShown, viewModel.Settings.SystemHealth.IsShown));
    Assert.False(viewModel.SystemStatus.IsHealthBadgeVisible);
    apiClient.Verify(c => c.GetHealthSummaryAsync(It.IsAny<CancellationToken>()), Times.Never);
    apiClient.Verify(c => c.GetAdminListAsync(MetadataListKind.Tags, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Profile_AccessTagsManageOnly_OpensSettingsAtAccessTags()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.AccessTagsManage);
    apiClient.Setup(c => c.GetAdminAccessTagsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
    apiClient.Setup(c => c.GetRoutingMapAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new RoutingMap([], [], []));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.CanUseAdmin);

    viewModel.ShowSettingsCommand.Execute(null);
    await viewModel.Settings.AccessTags.PendingLoad;

    Assert.Equal((true, false, false), (viewModel.CanManageAccessTags, viewModel.CanManageMetadata, viewModel.CanViewSystemHealth));
    Assert.Equal((AppArea.Settings, true, true), (viewModel.ActiveArea, viewModel.Settings.IsAccessTagsSelected, viewModel.Settings.AccessTags.IsShown));
    apiClient.Verify(c => c.GetAdminAccessTagsAsync(It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task ShowSettingsCommand_Admin_ShowsSettingsAndPollsTheSelectedPage()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth, UserProfile.SystemMaintain);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.CanUseAdmin);

    viewModel.ShowSettingsCommand.Execute(null);

    Assert.Equal((AppArea.Settings, true, false), (viewModel.ActiveArea, viewModel.IsSettingsShown, viewModel.IsDockShown));
    Assert.True(viewModel.Settings.SystemHealth.IsShown);
    Assert.True(viewModel.Settings.SystemHealth.CanMaintain);
    Assert.True(viewModel.LeaveProcessing());
    Assert.False(viewModel.Settings.SystemHealth.IsShown);
  }

  [Fact]
  public async Task SignOut_InSettings_HidesItAndForgetsThePermissions()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.CanUseAdmin);
    viewModel.ShowSettingsCommand.Execute(null);

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.Equal((AppArea.Search, false, null), (viewModel.ActiveArea, viewModel.CanUseAdmin, viewModel.Profile));
    Assert.False(viewModel.Settings.SystemHealth.IsShown);
    Assert.False(viewModel.SystemStatus.IsHealthBadgeVisible);
  }

  [Fact]
  public async Task ProblemAction_OpenProcessing_ShowsTheFailedUploads()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    apiClient.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList([], null, new UploadCounts(0, 0, 0, 0)));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.CanUseAdmin);
    viewModel.ShowSettingsCommand.Execute(null);

    viewModel.Settings.SystemHealth.ActCommand.Execute(new Client.Health.HealthProblemItem(new Client.Api.Health.HealthProblem("x", "warning", "t", "e", "open-processing", null), null));

    Assert.Equal((AppArea.Processing, UploadListFilter.Failed), (viewModel.ActiveArea, viewModel.Processing.Filter));
  }

  [Fact]
  public async Task ShowSystemStatusCommand_Badge_OpensSystemStatus()
  {
    Mock<IScriniumApiClient> apiClient = AdminApi(UserProfile.SystemHealth);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await WaitUntilAsync(() => viewModel.CanUseAdmin);
    viewModel.Settings.SelectCommand.Execute(SettingsPage.SearchIndex);

    viewModel.ShowSystemStatusCommand.Execute(null);

    Assert.Equal((AppArea.Settings, true), (viewModel.ActiveArea, viewModel.Settings.IsSystemStatusSelected));
  }

  [Fact]
  public async Task ShowProcessingCommand_SignedIn_ShowsTheScreenAndStartsItsList()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList([], null, new UploadCounts(0, 0, 0, 0)));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);

    viewModel.ShowProcessingCommand.Execute(null);

    Assert.Equal(AppArea.Processing, viewModel.ActiveArea);
    Assert.Equal((true, false, false, false), (viewModel.IsProcessingShown, viewModel.IsDockShown, viewModel.IsRailSearchActive, viewModel.IsRailOpenActive));
    Assert.True(viewModel.Processing.IsShown);
    await WaitUntilAsync(() => apiClient.Invocations.Any(i => i.Method.Name == nameof(IScriniumApiClient.ListUploadsAsync)));
  }

  [Fact]
  public void ShowProcessingCommand_SignedOut_StaysOnTheDock()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    viewModel.ShowProcessingCommand.Execute(null);

    Assert.Equal(AppArea.Search, viewModel.ActiveArea);
    Assert.False(viewModel.Processing.IsShown);
  }

  [Fact]
  public async Task LeaveProcessing_ProcessingShown_GoesBackToTheDockAndStopsTheList()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowProcessingCommand.Execute(null);

    Assert.True(viewModel.LeaveProcessing());

    Assert.True(viewModel.IsDockShown);
    Assert.True(viewModel.IsRailSearchActive);
    Assert.False(viewModel.Processing.IsShown);
    Assert.False(viewModel.LeaveProcessing());
  }

  // PREF-1: the Preferences screen, the theme switch and the remembered filter panel.
  [Fact]
  public void ShowPreferencesCommand_SignedOut_ShowsPreferences()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());
    List<string?> changed = [];
    viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

    viewModel.ShowPreferencesCommand.Execute(null);

    Assert.False(viewModel.IsSignedIn);
    Assert.True(viewModel.IsPreferencesShown);
    Assert.Equal(AppArea.Preferences, viewModel.ActiveArea);
    Assert.False(viewModel.IsDockShown);
    Assert.Contains(nameof(MainWindowViewModel.IsPreferencesShown), changed);
  }

  [Fact]
  public void LeaveProcessing_PreferencesShown_GoesBackToTheDock()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());
    viewModel.ShowPreferencesCommand.Execute(null);

    Assert.True(viewModel.LeaveProcessing());

    Assert.True(viewModel.IsDockShown);
    Assert.False(viewModel.IsPreferencesShown);
  }

  [Fact]
  public async Task SignOutCommand_PreferencesShown_StaysOnPreferences()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowPreferencesCommand.Execute(null);

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.False(viewModel.IsSignedIn);
    Assert.True(viewModel.IsPreferencesShown);
  }

  [Theory]
  [InlineData(true, ThemePreference.Light)]
  [InlineData(false, ThemePreference.Dark)]
  public void ToggleThemeCommand_ShownTheme_SetsTheOtherExplicitly(bool shownDark, ThemePreference expected)
  {
    LocalPreferencesService preferences = TestPreferences.Service();
    MainWindowViewModel viewModel = CreateWithPreferences(preferences);

    viewModel.ToggleThemeCommand.Execute(shownDark);

    Assert.Equal(expected, preferences.Current.Theme);
    Assert.Equal(expected == ThemePreference.Dark, viewModel.Preferences.IsThemeDark);
  }

  // UI-44: the filters lie over the results they filter.
  [Fact]
  public async Task FilterPanel_OpenedFromProcessing_ShowsTheSearch()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowProcessingCommand.Execute(null);

    viewModel.Search.Filters.Panel.IsOpen = true;

    Assert.True(viewModel.IsRailSearchActive);
    Assert.True(viewModel.Search.Filters.Panel.IsFlyout);
  }

  [Fact]
  public async Task FilterPanel_OpenedFromADocument_ShowsTheSearchAndKeepsTheDocument()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => new BundleSheets(id, 7, [new BundleSheet(id, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.OpenResultCommand.ExecuteAsync(viewModel.Search.Results[0]);

    viewModel.Search.Filters.Panel.IsOpen = true;

    Assert.True(viewModel.IsRailSearchActive);
    Assert.True(viewModel.Search.Filters.Panel.IsOpen);
    Assert.Single(viewModel.Documents.Documents);
  }

  // The rail's Search (UI-38).
  [Fact]
  public async Task SearchOrFiltersCommand_FromProcessing_OnlyShowsTheSearch()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowProcessingCommand.Execute(null);

    viewModel.SearchOrFiltersCommand.Execute(null);

    Assert.True(viewModel.IsRailSearchActive);
    Assert.False(viewModel.Search.Filters.Panel.IsOpen);
  }

  [Fact]
  public async Task SearchOrFiltersCommand_FromADocumentTab_OnlyShowsTheSearch()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => new BundleSheets(id, 7, [new BundleSheet(id, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    await viewModel.OpenResultCommand.ExecuteAsync(viewModel.Search.Results[0]);
    Assert.False(viewModel.IsRailSearchActive);

    viewModel.SearchOrFiltersCommand.Execute(null);

    Assert.True(viewModel.IsRailSearchActive);
    Assert.False(viewModel.Search.Filters.Panel.IsOpen);
  }

  [Fact]
  public async Task SearchOrFiltersCommand_OnTheSearch_OpensThenClosesTheFlyout()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);

    viewModel.SearchOrFiltersCommand.Execute(null);
    Assert.True(viewModel.Search.Filters.Panel.IsFlyout);

    viewModel.SearchOrFiltersCommand.Execute(null);
    Assert.False(viewModel.Search.Filters.Panel.IsOpen);
  }

  [Fact]
  public async Task SearchCommand_Answered_LeavesTheFiltersClosed()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowProcessingCommand.Execute(null);

    await viewModel.Search.SearchCommand.ExecuteAsync(null);
    await viewModel.Search.SearchCommand.ExecuteAsync(null);

    Assert.False(viewModel.Search.Filters.Panel.IsOpen);
  }

  // Leaving the search closes the filters.
  [Fact]
  public async Task ShowProcessingCommand_FilterPanelOpen_ClosesIt()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.Search.Filters.Panel.Toggle();

    viewModel.ShowProcessingCommand.Execute(null);

    Assert.False(viewModel.Search.Filters.Panel.IsOpen);
  }

  [Fact]
  public async Task OpenResultCommand_FilterPanelOpen_ClosesIt()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => new BundleSheets(id, 7, [new BundleSheet(id, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.Search.Filters.Panel.Toggle();

    await viewModel.OpenResultCommand.ExecuteAsync(viewModel.Search.Results[0]);

    Assert.False(viewModel.Search.Filters.Panel.IsOpen);
  }

  [Fact]
  public async Task ReportPagePressed_FilterFlyoutOpen_ClosesIt()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.Search.Filters.Panel.Toggle();

    viewModel.Documents.ReportPagePressed();

    Assert.False(viewModel.Search.Filters.Panel.IsOpen);
  }

  [Fact]
  public async Task CloseFlyouts_FilterFlyoutOpen_ClosesItOnce()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.Search.Filters.Panel.Toggle();

    Assert.True(viewModel.CloseFlyouts());
    Assert.False(viewModel.CloseFlyouts());
  }

  [Fact]
  public async Task ShowSearchCommand_FromProcessing_ShowsTheSearchTab()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowProcessingCommand.Execute(null);

    viewModel.ShowSearchCommand.Execute(null);

    Assert.True(viewModel.IsRailSearchActive);
    Assert.True(viewModel.Documents.IsSearchActive);
  }

  [Fact]
  public async Task SignOutCommand_WhileProcessingShows_GoesBackToTheDockAndClearsTheList()
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList([], null, new UploadCounts(3, 1, 0, 3)));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowProcessingCommand.Execute(null);
    await WaitUntilAsync(() => viewModel.Processing.Counts.All == 3);

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsDockShown);
    Assert.False(viewModel.Processing.IsShown);
    Assert.Equal(0, viewModel.Processing.Counts.All);
  }

  [Fact]
  public async Task SearchAnswered_WhileProcessingShows_ShowsTheResults()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowProcessingCommand.Execute(null);

    viewModel.Search.Query = "invoice";
    await viewModel.Search.SearchCommand.ExecuteAsync(null);

    Assert.True(viewModel.IsRailSearchActive);
  }

  [Fact]
  public async Task ProcessingOpenRequested_SignedIn_OpensTheBundleInTheDock()
  {
    Guid bundleId = Guid.NewGuid();
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetBundleSheetsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleSheets(bundleId, 10452, [new BundleSheet(bundleId, 1)]));
    apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([1]);
    UploadEntry ready = new(
      Guid.NewGuid(), bundleId, 10452, "a.pdf", "application/pdf", 10, 1, false, DateTimeOffset.UnixEpoch, UploadEntry.You,
      UploadEntry.ReadyState, null, [], null, null, true, false);
    apiClient.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList([ready], null, new UploadCounts(1, 0, 0, 1)));
    apiClient.Setup(c => c.GetUploadAsync(ready.JobId, It.IsAny<CancellationToken>())).ReturnsAsync(new UploadDetails(ready, []));
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.ShowProcessingCommand.Execute(null);
    await WaitUntilAsync(() => viewModel.Processing.Rows.Count == 1);
    viewModel.Processing.SelectedRow = viewModel.Processing.Rows[0];
    await WaitUntilAsync(() => viewModel.Processing.Timeline.CanOpen);

    viewModel.Processing.OpenSelectedCommand.Execute(null);

    Assert.True(viewModel.IsDockShown);
    DocumentViewModel document = Assert.Single(viewModel.Documents.Documents);
    Assert.Equal(bundleId, document.BundleId);
    Assert.True(viewModel.IsRailOpenActive);
  }

  [Theory]
  [InlineData(false, false, false)]
  [InlineData(true, false, true)]
  [InlineData(false, true, true)]
  [InlineData(true, true, true)]
  public void IsPreviewSuppressed_NarrowOrCrowded_KeepsThePreviewClosed(bool narrow, bool crowded, bool expected)
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    viewModel.IsSearchNarrow = narrow;
    viewModel.IsPreviewCrowded = crowded;

    Assert.Equal(expected, viewModel.Search.IsPreviewSuppressed);
  }

  private static async Task<(MainWindowViewModel ViewModel, List<(string Query, SearchFilters Filters)> Searches)> OnHomeWithAnOldSearchAsync()
  {
    Mock<IScriniumApiClient> apiClient = new();
    MainWindowViewModel viewModel = CreateViewModel(apiClient, SignedInFlow());
    List<(string, SearchFilters)> searches = [];
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), SearchViewModel.PageSize, It.IsAny<CancellationToken>()))
      .Callback((string query, SearchFilters filters, SearchSort _, int _, int _, CancellationToken _) => searches.Add((query, filters)))
      .ReturnsAsync(new SearchPage(0, 0, SearchViewModel.PageSize, []));
    apiClient.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new UploadList([], null, new UploadCounts(0, 0, 0, 0)));
    await viewModel.SignInCommand.ExecuteAsync(null);
    viewModel.Search.Query = "harbor";
    viewModel.Search.Filters.SetUploadedRange(new DateOnly(2020, 1, 1), new DateOnly(2020, 1, 2));
    await viewModel.Search.SearchCommand.ExecuteAsync(null);
    viewModel.ShowHomeCommand.Execute(null);
    searches.Clear();
    return (viewModel, searches);
  }

  [Fact]
  public async Task ShowHomeCommand_SignedIn_ShowsHomeAndEscapeLeavesIt()
  {
    (MainWindowViewModel viewModel, _) = await OnHomeWithAnOldSearchAsync();

    Assert.True(viewModel.IsHomeShown);
    Assert.True(viewModel.Home.IsShown);
    Assert.False(viewModel.IsDockShown);
    Assert.False(viewModel.IsRailSearchActive);

    Assert.True(viewModel.LeaveProcessing());
    Assert.False(viewModel.IsHomeShown);
    Assert.False(viewModel.Home.IsShown);
    Assert.True(viewModel.IsDockShown);
  }

  [Fact]
  public void ShowHomeCommand_SignedOut_DoesNothing()
  {
    MainWindowViewModel viewModel = CreateViewModel(new Mock<IScriniumApiClient>(), new Mock<ISignInFlow>());

    viewModel.ShowHomeCommand.Execute(null);

    Assert.False(viewModel.IsHomeShown);
  }

  [Fact]
  public async Task SignOut_OnHome_ClearsItAndShowsTheSearch()
  {
    (MainWindowViewModel viewModel, _) = await OnHomeWithAnOldSearchAsync();

    await viewModel.SignOutCommand.ExecuteAsync(null);

    Assert.False(viewModel.IsHomeShown);
    Assert.False(viewModel.Home.IsShown);
    Assert.Empty(viewModel.Home.Recent);
  }

  [Fact]
  public async Task OpenFilteredSearchAsync_TypeAndWeek_ReplacesTheOldSearchInOneRequest()
  {
    (MainWindowViewModel viewModel, List<(string Query, SearchFilters Filters)> searches) = await OnHomeWithAnOldSearchAsync();
    Guid type = Guid.NewGuid();

    await viewModel.OpenFilteredSearchAsync(new Client.Home.HomeSearch(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 27), type, "Invoice"));

    (string query, SearchFilters filters) = Assert.Single(searches);
    Assert.Equal("", query);
    Assert.Equal((new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 27)), (filters.UploadedFrom, filters.UploadedTo));
    Assert.Equal([type], filters.DocumentTypeIds);
    Assert.False(filters.RoutedToMe);
    Assert.True(viewModel.IsDockShown);
    Assert.Equal("Type: Invoice", viewModel.Search.QuickFilters.Type.Text);
  }

  [Fact]
  public async Task OpenFilteredSearchAsync_NoFilters_SearchesWithoutAny()
  {
    (MainWindowViewModel viewModel, List<(string Query, SearchFilters Filters)> searches) = await OnHomeWithAnOldSearchAsync();

    await viewModel.OpenFilteredSearchAsync(new Client.Home.HomeSearch());

    (string query, SearchFilters filters) = Assert.Single(searches);
    Assert.Equal("", query);
    Assert.Null(filters.UploadedFrom);
    Assert.Empty(viewModel.Search.FilterChips);
  }

  [Fact]
  public async Task HomeRoutedFigure_Clicked_SearchesRoutedToMe()
  {
    (MainWindowViewModel viewModel, List<(string Query, SearchFilters Filters)> searches) = await OnHomeWithAnOldSearchAsync();

    await viewModel.Home.RoutedToMe.OpenCommand.ExecuteAsync(null);
    await viewModel.PendingHomeSearch;

    Assert.True(Assert.Single(searches).Filters.RoutedToMe);
  }

  [Fact]
  public async Task HomeShowMyUploads_Clicked_OpensProcessingAtMine()
  {
    (MainWindowViewModel viewModel, _) = await OnHomeWithAnOldSearchAsync();

    viewModel.Home.ShowMyUploadsCommand.Execute(null);

    Assert.True(viewModel.IsProcessingShown);
    Assert.Equal(UploadListFilter.Mine, viewModel.Processing.Filter);
  }

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int i = 0; i < 10_000 && !condition(); i++)
    {
      await Task.Yield();
    }

    Assert.True(condition(), "The condition did not become true.");
  }

  private static AuthenticationService CreateAuthentication(Mock<ISignInFlow> flow) =>
    CreateAuthentication(flow, new Mock<ITokenClient>(), new FakeTimeProvider());

  private static AuthenticationService CreateAuthentication(Mock<ISignInFlow> flow, Mock<ITokenClient> tokenClient, FakeTimeProvider time) =>
    new(flow.Object, new InMemoryTokenStore(time), tokenClient.Object, time, NullLogger<AuthenticationService>.Instance);

  private static Mock<ISignInFlow> SignedInFlow()
  {
    Mock<ISignInFlow> flow = new();
    flow.Setup(f => f.SignInAsync(It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SignInResult("access-123", null, TestTokens.IdToken("user")));
    return flow;
  }

  // Searches answer one hit unless a test sets them up after creating the view model.
  private static MainWindowViewModel CreateViewModel(Mock<IScriniumApiClient> apiClient, Mock<ISignInFlow> flow) =>
    CreateViewModel(apiClient, CreateAuthentication(flow));

  private static MainWindowViewModel CreateWithPreferences(LocalPreferencesService preferences)
  {
    Mock<IScriniumApiClient> apiClient = new();
    return CreateViewModel(
      apiClient,
      CreateAuthentication(new Mock<ISignInFlow>()),
      new UploadViewModel(apiClient.Object, new Mock<IFilePicker>().Object, TimeProvider.System, new UploadChoiceViewModel(apiClient.Object, new MetadataLists(apiClient.Object, TimeProvider.System))),
      preferences: preferences);
  }

  // An API whose caller has the given permissions and whose health has one warning.
  private static Mock<IScriniumApiClient> AdminApi(params string[] permissions)
  {
    Mock<IScriniumApiClient> apiClient = new();
    apiClient.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(TestProfiles.With("Admin", permissions));
    apiClient.Setup(c => c.GetHealthSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new Client.Api.Health.HealthSummary(DateTime.UtcNow, 0, 1));
    apiClient.Setup(c => c.GetHealthAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("not in this test"));
    return apiClient;
  }

  private static MainWindowViewModel CreateViewModel(Mock<IScriniumApiClient> apiClient, AuthenticationService authentication) =>
    CreateViewModel(apiClient, authentication, new UploadViewModel(apiClient.Object, new Mock<IFilePicker>().Object, TimeProvider.System, new UploadChoiceViewModel(apiClient.Object, new MetadataLists(apiClient.Object, TimeProvider.System))));

  private static MainWindowViewModel CreateViewModel(Mock<IScriniumApiClient> apiClient, AuthenticationService authentication, IOptions<ScriniumClientOptions> options) =>
    CreateViewModel(apiClient, authentication, new UploadViewModel(apiClient.Object, new Mock<IFilePicker>().Object, TimeProvider.System, new UploadChoiceViewModel(apiClient.Object, new MetadataLists(apiClient.Object, TimeProvider.System))), options);

  private static MainWindowViewModel CreateViewModel(
    Mock<IScriniumApiClient> apiClient,
    AuthenticationService authentication,
    UploadViewModel upload,
    IOptions<ScriniumClientOptions>? options = null,
    TimeProvider? processingClock = null,
    LocalPreferencesService? preferences = null)
  {
    LocalPreferencesService prefs = preferences ?? TestPreferences.Service();
    apiClient.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(1, 0, SearchViewModel.PageSize, [new SearchHit(Guid.NewGuid(), Guid.NewGuid(), 1, 7)]));
    return new(
      apiClient.Object,
      authentication,
      options ?? Options,
      new SearchViewModel(apiClient.Object, TimeProvider.System, new MetadataLists(apiClient.Object, TimeProvider.System), prefs),
      upload,
      new DocumentWorkspaceViewModel(apiClient.Object, prefs),
      new HomeViewModel(apiClient.Object, authentication, new MetadataLists(apiClient.Object, TimeProvider.System), new FakeTimeProvider()),
      new SystemStatusViewModel(apiClient.Object, authentication, new FakeTimeProvider()),
      new ProcessingViewModel(apiClient.Object, authentication, upload, processingClock ?? new FakeTimeProvider()),
      new SettingsViewModel(new SystemHealthViewModel(apiClient.Object, new FakeTimeProvider()), new SearchIndexViewModel(apiClient.Object, new FakeTimeProvider()), new TagListViewModel(apiClient.Object, new MetadataLists(apiClient.Object, TimeProvider.System), new FakeTimeProvider()), new DocumentTypeListViewModel(apiClient.Object, new MetadataLists(apiClient.Object, TimeProvider.System), new FakeTimeProvider()), new AccessTagListViewModel(apiClient.Object, new MetadataLists(apiClient.Object, TimeProvider.System), new FakeTimeProvider()), new StatusListViewModel(apiClient.Object, new MetadataLists(apiClient.Object, TimeProvider.System), new FakeTimeProvider())),
      Help(),
      prefs,
      new PreferencesViewModel(prefs, options ?? Options),
      new AccountViewModel(apiClient.Object, authentication, new FakeTimeProvider()));
  }

  private static HelpViewModel Help() => new(ScriniumClientOptions.DefaultUserGuideUrl, new Mock<IThirdPartyNotices>().Object, "1.0.0");
}