using System.Net;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.DocumentGenerator.Load;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SearchLoadRunnerTests : IDisposable
{
  private const int Seed = 1;
  private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(20);
  private static readonly Guid FirstHit = new("11111111-1111-1111-1111-111111111111");

  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 14, 0, 0, TimeSpan.Zero));
  private readonly StringWriter _output = new();
  private readonly List<string> _calls = [];

  public void Dispose() => _output.Dispose();

  [Fact]
  public async Task RunAsync_Actions_SendTheDesktopsRequestsInOrder()
  {
    int exit = await RunAsync([Api(Page(total: 51, hits: 1))], TimeSpan.FromSeconds(100));

    Assert.Equal(0, exit);
    Assert.Equal(ExpectedCalls(100, a => a.LoadsNextPage, a => a.OpensSimilar), _calls);
    Assert.Contains(_calls, c => c.EndsWith("offset 50 limit 50", StringComparison.Ordinal));
    Assert.Contains(_calls, c => c.StartsWith("similar", StringComparison.Ordinal));
  }

  [Fact]
  public async Task RunAsync_OnePageAndNoHits_NeverAsksForMoreOrSimilar()
  {
    await RunAsync([Api(Page(total: 50, hits: 0))], TimeSpan.FromSeconds(100));

    Assert.Equal(ExpectedCalls(100, _ => false, _ => false), _calls);
  }

  [Fact]
  public async Task RunAsync_TwoClients_TakeTurns()
  {
    await RunAsync([Api(Page(0, 0), "user "), Api(Page(0, 0), "admin ")], TimeSpan.FromSeconds(4));

    Assert.Equal(["user", "admin", "user", "admin"], _calls.Where(c => c.Contains(" search ", StringComparison.Ordinal)).Select(c => c.Split(' ')[0]));
  }

  [Fact]
  public async Task RunAsync_TooManyRunning_SkipsTheRestAndCountsThemAsBehind()
  {
    Mock<IScriniumApiClient> api = new();
    int started = 0;
    api.Setup(a => a.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Returns(async (string _, SearchFilters _, SearchSort _, int _, int _, CancellationToken ct) =>
      {
        started++;
        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        return Page(0, 0);
      });

    int exit = await RunAsync([api.Object], TimeSpan.FromSeconds(10), maxInFlight: 2);

    Assert.Equal((0, 2), (exit, started));
    Assert.Equal("14:00:10  actions 2 · requests 0 · failed 0 · behind 8 · in flight 2 · no average yet (seen by this tool)", Lines()[0]);
    Assert.StartsWith("Finished  actions 2 · requests 0 · failed 0 · behind 8 ", Lines()[^1], StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_Every10Seconds_PrintsAProgressLineThenASummary()
  {
    int exit = await RunAsync([Api(Page(0, 0), takes: TimeSpan.FromMilliseconds(40))], TimeSpan.FromSeconds(20));

    Assert.Equal(0, exit);
    Assert.Equal(
      [
        "14:00:10  actions 10 · requests 18 · failed 0 · behind 0 · in flight 1 · 40 ms average (seen by this tool)",
        "14:00:20  actions 20 · requests 38 · failed 0 · behind 0 · in flight 1 · 40 ms average (seen by this tool)",
        "Finished  actions 20 · requests 40 · failed 0 · behind 0 · in flight 0 · 40 ms average (seen by this tool)",
      ],
      Lines());
  }

  [Theory]
  [InlineData(1, 0)]
  [InlineData(2, 0)]
  [InlineData(3, 1)]
  public async Task RunAsync_SomeRequestsFail_FailsAboveOnePercent(int failures, int expectedExit)
  {
    // 100 actions of 2 requests: 2 failures are exactly 1%.
    int left = failures;
    Mock<IScriniumApiClient> api = ApiMock(Page(0, 0));
    api.Setup(a => a.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()))
      .Returns(() => left-- > 0 ? throw new ScriniumApiException("The API failed.", HttpStatusCode.InternalServerError) : Task.FromResult(Facets()));

    int exit = await RunAsync([api.Object], TimeSpan.FromSeconds(100));

    Assert.Equal(expectedExit, exit);
    Assert.Contains($"requests 200 · failed {failures} ·", Lines()[^1], StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_SearchFails_StillAsksForTheFilterCounts()
  {
    Mock<IScriniumApiClient> api = ApiMock(Page(51, 1));
    api.Setup(a => a.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API failed.", HttpStatusCode.InternalServerError));

    int exit = await RunAsync([api.Object], TimeSpan.FromSeconds(50));

    Assert.Equal(1, exit);
    Assert.Equal(50, _calls.Count);
    Assert.All(_calls, c => Assert.StartsWith("facets", c, StringComparison.Ordinal));
  }

  [Fact]
  public async Task RunAsync_ApiUnreachableAtTheFirstRequest_StopsAndSaysHowToStartIt()
  {
    Mock<IScriniumApiClient> api = ApiMock(Page(0, 0));
    api.Setup(a => a.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached."));

    int exit = await RunAsync([api.Object], TimeSpan.FromMinutes(10));

    Assert.Equal(1, exit);
    Assert.Empty(_calls);
    Assert.Equal("The API did not answer: The API cannot be reached.", Lines()[0]);
    Assert.Contains("docker/up.ps1", Lines()[1], StringComparison.Ordinal);
    Assert.True(_time.GetUtcNow() < new DateTimeOffset(2026, 12, 24, 14, 0, 5, TimeSpan.Zero));
  }

  [Fact]
  public async Task RunAsync_Cancelled_PrintsTheSummaryAndSucceeds()
  {
    using (CancellationTokenSource stop = new())
    using (ITimer timer = _time.CreateTimer(_ => stop.Cancel(), null, TimeSpan.FromSeconds(5.5), Timeout.InfiniteTimeSpan))
    {
      int exit = await RunAsync([Api(Page(0, 0))], TimeSpan.FromMinutes(10), stop: stop);

      Assert.Equal(0, exit);
      Assert.StartsWith("Finished  actions 5 · requests 10 · failed 0 ", Assert.Single(Lines()), StringComparison.Ordinal);
    }
  }

  [Fact]
  public void Constructor_NoClients_Throws()
  {
    Assert.Throws<ArgumentException>(() => new SearchLoadRunner([], new SearchLoadPlan(60, SearchLoadPattern.Steady, 1), new SearchQueryMix(Seed), _time, _output));
  }

  // The calls of the first count actions of the seed.
  private static List<string> ExpectedCalls(int count, Func<SearchAction, bool> nextPage, Func<SearchAction, bool> similar)
  {
    SearchQueryMix mix = new(Seed);
    List<string> calls = [];
    for (int i = 0; i < count; i++)
    {
      SearchAction action = mix.Next();
      calls.Add($"search '{action.Query}' {action.Sort} offset 0 limit 50");
      calls.Add($"facets '{action.Query}' 10 10 10");
      if (nextPage(action))
      {
        calls.Add($"search '{action.Query}' {action.Sort} offset 50 limit 50");
      }

      if (similar(action))
      {
        calls.Add($"similar {FirstHit} limit 50");
      }
    }

    return calls;
  }

  private static SearchPage Page(long total, int hits) =>
    new(total, 0, 50, [.. Enumerable.Range(0, hits).Select(_ => new SearchHit(Guid.NewGuid(), FirstHit, 1, 10001))]);

  private static SearchFacets Facets() => new([], [], [], [], null, new FacetHistogram("day", "UTC", []), 1);

  private IScriniumApiClient Api(SearchPage page, string name = "", TimeSpan takes = default) => ApiMock(page, name, takes).Object;

  // An API that notes each call and answers after a time on the fake clock.
  private Mock<IScriniumApiClient> ApiMock(SearchPage page, string name = "", TimeSpan takes = default)
  {
    async Task<T> AnswerAsync<T>(string call, T answer, CancellationToken ct)
    {
      _calls.Add(name + call);
      if (takes > TimeSpan.Zero)
      {
        await Task.Delay(takes, _time, ct);
      }

      return answer;
    }

    Mock<IScriniumApiClient> api = new();
    api.Setup(a => a.SearchAsync(It.IsAny<string>(), SearchFilters.None, It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Returns((string query, SearchFilters _, SearchSort sort, int offset, int limit, CancellationToken ct) => AnswerAsync($"search '{query}' {sort} offset {offset} limit {limit}", page, ct));
    api.Setup(a => a.GetSearchFacetsAsync(It.IsAny<string>(), SearchFilters.None, It.IsAny<FacetLimits>(), It.IsAny<CancellationToken>()))
      .Returns((string query, SearchFilters _, FacetLimits limits, CancellationToken ct) => AnswerAsync($"facets '{query}' {limits.Tags} {limits.Uploaders} {limits.Authors}", Facets(), ct));
    api.Setup(a => a.GetSimilarAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Returns((Guid bundle, int limit, CancellationToken ct) => AnswerAsync($"similar {bundle} limit {limit}", new SimilarDocuments(bundle, []), ct));
    return api;
  }

  // One search a second. The clock is moved from a pool thread without a synchronization context, so whatever is due
  // runs inside Advance and every run is the same.
  private Task<int> RunAsync(IReadOnlyList<IScriniumApiClient> clients, TimeSpan duration, int maxInFlight = 8, CancellationTokenSource? stop = null)
  {
    _time.SetLocalTimeZone(TimeZoneInfo.Utc);
    SearchLoadRunner runner = new(clients, new SearchLoadPlan(60, SearchLoadPattern.Steady, maxInFlight), new SearchQueryMix(Seed), _time, _output);
    return Task.Run(async () =>
    {
      Task<int> run = runner.RunAsync(duration, stop?.Token ?? CancellationToken.None);
      for (int step = 0; !run.IsCompleted; step++)
      {
        Assert.True(step < 1_000_000, "The run did not finish.");
        _time.Advance(Step);
        await Task.Yield();
      }

      return await run;
    });
  }

  private string[] Lines() => _output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
}