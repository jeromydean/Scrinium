using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Home;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests.Home;

public sealed class HomeViewModelTests : IDisposable
{
  private static readonly DateOnly Monday = new(2026, 12, 21);
  private static readonly DateOnly FirstWeek = new(2026, 6, 29);
  private static readonly Guid Me = Guid.Parse("a11ce000-0000-4000-8000-000000000033");
  private static readonly DocumentTypeSummary[] Types = Enumerable.Range(1, 5)
    .Select(i => new DocumentTypeSummary(new Guid(i, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]), "Type " + i, null, false)).ToArray();

  private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero));
  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly Mock<IAuthenticationService> _authentication = new();
  private readonly MetadataLists _lists;
  private readonly HomeViewModel _home;
  private readonly List<HomeSearch> _searches = [];
  private readonly List<UploadListFilter> _tabs = [];
  private List<UploadEntry> _uploads = [HomeUploads.Ready("done.pdf")];
  private bool _routed = true;
  private int _calls;

  // Awaited by every answer of the API.
  private Func<string, CancellationToken, Task> _gate = (_, _) => Task.CompletedTask;

  public HomeViewModelTests()
  {
    _authentication.SetupGet(a => a.IsSignedIn).Returns(true);
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Returns(async (string _, SearchFilters filters, SearchSort _, int offset, int limit, CancellationToken ct) =>
      {
        await AnswerAsync(filters.RoutedToMe ? "routed" : filters.UploadedBy.Count > 0 ? "mine" : "recent", ct);
        return filters.RoutedToMe ? new SearchPage(23, 0, limit, [])
          : filters.UploadedBy.Count > 0 ? new SearchPage(412, 0, limit, [])
          : new SearchPage(48_212, offset, limit, Enumerable.Range(1, 6).Select(i => new SearchHit(Guid.NewGuid(), Guid.NewGuid(), 1, i)).ToList());
      });
    _api.Setup(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Returns(async (string _, SearchFilters filters, int _, int _, CancellationToken ct) =>
      {
        await AnswerAsync(filters.DocumentTypeIds.Count > 0 ? "type" : "totals", ct);
        return Facets(filters.DocumentTypeIds.Count > 0 ? 10 : 100);
      });
    _api.Setup(c => c.ListUploadsAsync(It.IsAny<UploadListFilter>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Returns(async (UploadListFilter _, string? _, int _, CancellationToken ct) =>
      {
        await AnswerAsync("uploads", ct);
        return new UploadList(_uploads, null, new UploadCounts(9, 7, 2, 5));
      });
    _api.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>(Types, "d"));
    _api.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([], "t"));
    _api.Setup(c => c.GetAccessTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => new MetadataList<AccessTagSummary>(_routed ? [new AccessTagSummary(Guid.NewGuid(), "Finance review", "teal", null, [], false, true)] : [], "a"));
    _lists = new MetadataLists(_api.Object, _clock);
    _home = new HomeViewModel(_api.Object, _authentication.Object, _lists, _clock);
    _home.SetCaller(Me, "Alex Morgan");
    _home.SearchRequested += (_, search) => _searches.Add(search);
    _home.ProcessingRequested += (_, tab) => _tabs.Add(tab);
  }

  private Func<int, FacetHistogram>? _histogram;

  public void Dispose() => _home.Dispose();

  private Task AnswerAsync(string call, CancellationToken ct)
  {
    Interlocked.Increment(ref _calls);
    return _gate(call, ct);
  }

  private SearchFacets Facets(int count) => new(
    Types.Select((t, i) => new FacetDocumentType(t.Id, 50 - i)).Append(new FacetDocumentType(null, 99)).ToList(),
    [],
    [],
    [],
    0,
    _histogram?.Invoke(count) ?? new FacetHistogram("week", "UTC", Enumerable.Range(0, 26).Select(i => new FacetHistogramBucket(FirstWeek.AddDays(7 * i), count)).ToList()),
    1);

  private void Fail(params string[] calls) =>
    _gate = (call, _) => calls.Contains(call) ? throw new ScriniumApiException("not now") : Task.CompletedTask;

  private async Task ShowAsync()
  {
    await _lists.LoadAsync(TestContext.Current.CancellationToken);
    _home.IsShown = true;
    await _home.Pending;
  }

  private static async Task WaitUntilAsync(Func<bool> condition)
  {
    for (int i = 0; i < 10_000 && !condition(); i++)
    {
      await Task.Yield();
    }

    Assert.True(condition(), "The condition did not become true.");
  }

  [Fact]
  public async Task IsShown_FirstTime_LoadsEveryPartInNineCalls()
  {
    await ShowAsync();

    Assert.Equal("Good morning, Alex Morgan", _home.Greeting);
    Assert.Equal([48_212, 100, 7, 23, 2], _home.Figures.Select(f => f.Value ?? -1));
    Assert.Equal("412 by you", _home.AddedThisWeek.Note);
    Assert.Equal(6, _home.Recent.Count);
    Assert.Equal("done.pdf", Assert.Single(_home.Uploads).FileName);
    Assert.NotNull(_home.Chart);
    Assert.Equal(["Type 1", "Type 2", "Type 3", "Type 4", "Other"], _home.Chart.Series.Select(s => s.Name));
    Assert.Equal(60, _home.Chart.Series[^1].Values[0]);
    Assert.True(_home.HasChart);
    Assert.Equal(9, _calls);
  }

  [Fact]
  public async Task IsShown_FirstTime_AsksForTheWeeksAndTheCallersUploads()
  {
    await ShowAsync();

    _api.Verify(c => c.GetSearchFacetsAsync("", It.Is<SearchFilters>(f => f.UploadedFrom == FirstWeek && f.UploadedTo == null), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Exactly(5));
    _api.Verify(c => c.SearchAsync("", It.Is<SearchFilters>(f => f.UploadedFrom == Monday && f.UploadedTo == Monday.AddDays(6) && f.UploadedBy.SequenceEqual(new[] { Me.ToString() })), It.IsAny<SearchSort>(), 0, 1, It.IsAny<CancellationToken>()), Times.Once);
    _api.Verify(c => c.SearchAsync("", SearchFilters.None, SearchSort.UploadedNewest, 0, 6, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Load_SlowAnswers_NeverMoreThanFourAtOnce()
  {
    TaskCompletionSource release = new();
    int running = 0;
    int most = 0;
    _gate = async (_, _) =>
    {
      most = Math.Max(most, Interlocked.Increment(ref running));
      await release.Task;
      Interlocked.Decrement(ref running);
    };
    await _lists.LoadAsync(TestContext.Current.CancellationToken);

    _home.IsShown = true;
    await WaitUntilAsync(() => running == HomeViewModel.Concurrency);
    release.SetResult();
    await _home.Pending;

    Assert.Equal(4, most);
    Assert.Equal(9, _calls);
  }

  [Theory]
  [InlineData("recent")]
  [InlineData("totals")]
  [InlineData("type")]
  [InlineData("uploads")]
  [InlineData("routed")]
  [InlineData("mine")]
  public async Task Load_OneCallFails_OnlyItsPartFails(string call)
  {
    Fail(call);

    await ShowAsync();

    Assert.Equal(call == "recent", _home.RecentPart.HasFailed);
    Assert.Equal(call is "totals" or "type", _home.ChartPart.HasFailed);
    Assert.Equal(call == "uploads", _home.UploadsPart.HasFailed);
    Assert.Equal(call == "recent", _home.Visible.HasFailed);
    Assert.Equal(call == "totals", _home.AddedThisWeek.HasFailed);
    Assert.Equal(call == "uploads", _home.ProcessingNow.HasFailed);
    Assert.Equal(call == "uploads", _home.FailedUploads.HasFailed);
    Assert.Equal(call == "routed", _home.RoutedToMe.HasFailed);
    Assert.Equal(call == "mine" ? "" : "412 by you", _home.AddedThisWeek.Note);
  }

  [Fact]
  public async Task Retry_FailedPart_LoadsOnlyThatPart()
  {
    Fail("recent");
    await ShowAsync();
    _gate = (_, _) => Task.CompletedTask;
    _calls = 0;

    await _home.RecentPart.RetryCommand.ExecuteAsync(null);

    Assert.True(_home.RecentPart.IsShown);
    Assert.Equal(6, _home.Recent.Count);
    Assert.Equal(1, _calls);
  }

  [Fact]
  public async Task OpenCommand_FailedFigure_TriesAgainInsteadOfOpening()
  {
    Fail("routed");
    await ShowAsync();
    Assert.Equal(HomeFigure.FailedNote, _home.RoutedToMe.NoteText);
    _gate = (_, _) => Task.CompletedTask;

    await _home.RoutedToMe.OpenCommand.ExecuteAsync(null);

    Assert.Equal(23, _home.RoutedToMe.Value);
    Assert.False(_home.RoutedToMe.HasFailed);
    Assert.Empty(_searches);
  }

  [Fact]
  public async Task IsShown_AgainWithinFiveMinutes_AsksForNothing()
  {
    await ShowAsync();
    _calls = 0;

    _home.IsShown = false;
    _clock.Advance(HomeViewModel.CacheTime - TimeSpan.FromSeconds(1));
    _home.IsShown = true;
    await _home.Pending;
    Assert.Equal(0, _calls);

    _home.IsShown = false;
    _clock.Advance(TimeSpan.FromSeconds(1));
    _home.IsShown = true;
    await _home.Pending;
    Assert.Equal(9, _calls);
  }

  [Fact]
  public async Task RefreshCommand_WithinFiveMinutes_LoadsAgain()
  {
    await ShowAsync();
    _calls = 0;

    await _home.RefreshCommand.ExecuteAsync(null);

    Assert.Equal(9, _calls);
  }

  [Fact]
  public async Task OnUploadFinished_SeveralWhileShown_LoadsOnceAfterAMoment()
  {
    await ShowAsync();
    _calls = 0;

    _home.OnUploadFinished();
    Task reload = _home.Pending;
    _home.OnUploadFinished();
    Assert.Equal(0, _calls);
    _clock.Advance(HomeViewModel.ReloadDelay);
    await reload;

    Assert.Equal(9, _calls);
  }

  [Fact]
  public async Task OnUploadFinished_WhileHidden_LoadsWhenShownNext()
  {
    await ShowAsync();
    _home.IsShown = false;
    _calls = 0;

    _home.OnUploadFinished();
    await _home.Pending;
    Assert.Equal(0, _calls);

    _home.IsShown = true;
    await _home.Pending;
    Assert.Equal(9, _calls);
  }

  [Fact]
  public async Task OnUploadAccepted_WhileShown_LoadsOnlyTheUploads()
  {
    await ShowAsync();
    _calls = 0;
    _uploads = [HomeUploads.Running("new.pdf")];

    _home.OnUploadAccepted();
    await _home.Pending;

    Assert.Equal("new.pdf", Assert.Single(_home.Uploads).FileName);
    Assert.Equal(1, _calls);
  }

  [Fact]
  public async Task Uploads_InProgress_RefreshAloneUntilHidden()
  {
    UploadEntry running = HomeUploads.Running("scan.tiff");
    _uploads = [running];
    await ShowAsync();
    HomeUploadRow row = Assert.Single(_home.Uploads);
    _calls = 0;

    _uploads = [running with { Progress = new UploadProgress(3, 9) }];
    _clock.Advance(ProcessingViewModel.ActiveRefreshInterval);
    await WaitUntilAsync(() => row.StageText == "OCR 3 / 9");
    Assert.Same(row, Assert.Single(_home.Uploads));
    Assert.Equal(1, _calls);

    _home.IsShown = false;
    _clock.Advance(ProcessingViewModel.ActiveRefreshInterval * 3);
    Assert.Equal(1, _calls);
  }

  [Fact]
  public async Task Uploads_OneBecomesSearchable_LoadsTheRestAgain()
  {
    UploadEntry running = HomeUploads.Running("scan.tiff");
    _uploads = [running];
    await ShowAsync();
    _calls = 0;

    // Ready, but the index doesn't have it yet: the rest would still answer without it.
    _uploads = [running with { State = UploadEntry.ReadyState }];
    _clock.Advance(ProcessingViewModel.ActiveRefreshInterval);
    await WaitUntilAsync(() => _home.Uploads[0].IsReady);
    Assert.Equal(1, _calls);

    _uploads = [running with { State = UploadEntry.ReadyState, Indexed = true }];
    await WaitUntilAsync(() =>
    {
      _clock.Advance(ProcessingViewModel.ActiveRefreshInterval);
      return _calls >= 11;
    });
    await _home.Pending;

    // One more refresh of the uploads, then all nine; nothing after that.
    Assert.Equal(11, _calls);
    _clock.Advance(ProcessingViewModel.ActiveRefreshInterval * 3);
    Assert.Equal(11, _calls);
  }

  [Fact]
  public async Task Clear_WhileLoading_ShowsNothingOfTheOldAnswers()
  {
    TaskCompletionSource release = new();
    List<CancellationToken> tokens = [];
    _gate = (_, ct) =>
    {
      tokens.Add(ct);
      return release.Task;
    };
    await _lists.LoadAsync(TestContext.Current.CancellationToken);
    _home.IsShown = true;
    Task loading = _home.Pending;

    _authentication.SetupGet(a => a.IsSignedIn).Returns(false);
    _home.Clear();
    release.SetResult();
    await loading;

    Assert.All(tokens, t => Assert.True(t.IsCancellationRequested));
    Assert.Empty(_home.Recent);
    Assert.Empty(_home.Uploads);
    Assert.Null(_home.Chart);
    Assert.All(_home.Figures, f => Assert.Null(f.Value));
    Assert.Equal("", _home.AddedThisWeek.Note);
    Assert.False(_home.RecentPart.HasFailed || _home.RecentPart.IsLoaded);
    Assert.False(_home.RoutedToMe.IsVisible);
  }

  [Fact]
  public async Task IsShown_AfterClear_LoadsForTheNextPerson()
  {
    await ShowAsync();
    _home.Clear();
    _calls = 0;

    _home.IsShown = true;
    await _home.Pending;

    // Without "by you": the next person isn't known yet.
    Assert.Equal(8, _calls);
    _home.SetCaller(Guid.NewGuid(), "Robin");
    await _home.Pending;
    Assert.Equal(9, _calls);
    Assert.Equal("Good morning, Robin", _home.Greeting);
  }

  [Fact]
  public async Task Load_NoRoutedTags_LeavesTheFigureAndItsCallOut()
  {
    _routed = false;

    await ShowAsync();

    Assert.False(_home.RoutedToMe.IsVisible);
    Assert.Equal(8, _calls);
  }

  [Fact]
  public async Task ListsChanged_AfterTheLoad_AddsTheRoutedFigureAndTheTypesNames()
  {
    _home.IsShown = true;
    await _home.Pending;
    Assert.False(_home.RoutedToMe.IsVisible);
    Assert.Equal("Unknown type", _home.Chart?.Series[0].Name);

    await _lists.LoadAsync(TestContext.Current.CancellationToken);
    await _home.Pending;

    Assert.True(_home.RoutedToMe.IsVisible);
    Assert.Equal(23, _home.RoutedToMe.Value);
    Assert.Equal("Type 1", _home.Chart?.Series[0].Name);
  }

  [Fact]
  public async Task Load_OnlyRecentWeeks_ShowsDailyTotalsWithoutTheTypeCalls()
  {
    _histogram = _ => new FacetHistogram("week", "UTC", [new FacetHistogramBucket(Monday, 5)]);

    await ShowAsync();

    Assert.True(_home.Chart?.IsDaily);
    Assert.Equal("Documents added per day", _home.ChartTitle);
    _api.Verify(c => c.GetSearchFacetsAsync("", It.Is<SearchFilters>(f => f.UploadedFrom == new DateOnly(2026, 11, 28)), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
    Assert.Equal(6, _calls);
  }

  [Theory]
  [InlineData(0, "No documents yet", true)]
  [InlineData(8, "No documents were added in the last 26 weeks", false)]
  public async Task Load_EmptyChart_SaysWhyAndOffersUploadOnlyWithoutDocuments(long visible, string text, bool offersUpload)
  {
    _histogram = _ => new FacetHistogram("week", "UTC", []);
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), SearchFilters.None, It.IsAny<SearchSort>(), It.IsAny<int>(), 6, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(visible, 0, 6, []));

    await ShowAsync();

    Assert.True(_home.IsChartEmpty);
    Assert.False(_home.HasChart);
    Assert.Equal(text, _home.ChartEmptyText);
    Assert.Equal(offersUpload, _home.IsUploadOffered);
  }

  [Fact]
  public async Task Figures_Clicked_OpenWhatTheyCount()
  {
    await ShowAsync();

    foreach (HomeFigure figure in _home.Figures)
    {
      await figure.OpenCommand.ExecuteAsync(null);
    }

    _home.ShowAllCommand.Execute(null);
    _home.ShowMyUploadsCommand.Execute(null);

    Assert.Equal([new HomeSearch(), new HomeSearch(Monday, Monday.AddDays(6)), new HomeSearch(RoutedToMe: true), new HomeSearch()], _searches);
    Assert.Equal([UploadListFilter.InProgress, UploadListFilter.Failed, UploadListFilter.Mine], _tabs);
  }

  [Fact]
  public async Task OpenSegment_TypeAndOther_OpenTheWeekWithAndWithoutTheType()
  {
    await ShowAsync();

    _home.OpenSegment(1, 25);
    _home.OpenSegment(4, 0);
    _home.OpenSegment(9, 0);

    Assert.Equal([new HomeSearch(Monday, Monday.AddDays(6), Types[1].Id, "Type 2"), new HomeSearch(FirstWeek, FirstWeek.AddDays(6))], _searches);
  }

  [Fact]
  public async Task OpenUpload_ReadyOrFailed_OpensTheDocumentOrMine()
  {
    _uploads = [HomeUploads.Ready("done.pdf"), HomeUploads.Failed("locked.xlsx", "The file is password-protected.")];
    List<UploadEntry> opened = [];
    _home.UploadedDocumentRequested += (_, entry) => opened.Add(entry);
    await ShowAsync();

    _home.OpenUploadCommand.Execute(_home.Uploads[0]);
    _home.OpenUploadCommand.Execute(_home.Uploads[1]);

    Assert.Equal("done.pdf", Assert.Single(opened).FileName);
    Assert.Equal([UploadListFilter.Mine], _tabs);
    Assert.Equal("The file is password-protected.", _home.Uploads[1].Reason);
  }

  [Fact]
  public async Task FailedUploads_AboveZero_WarnsAndPointsToProcessing()
  {
    await ShowAsync();

    Assert.True(_home.FailedUploads.IsAboveZero);
    Assert.Equal("Failed uploads: 2, Open Processing to retry", _home.FailedUploads.AccessibleName);
  }
}