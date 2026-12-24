using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// ADMIN-4: what the search endpoints record in SearchActivity.
public sealed class SearchActivityFilterTests : IClassFixture<ScriniumApiFactory>, IDisposable
{
  private readonly ScriniumApiFactory _factory;
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
  private readonly TestMeterFactory _meters = new();
  private readonly SearchActivity _activity;

  public SearchActivityFilterTests(ScriniumApiFactory factory)
  {
    _factory = factory;
    _activity = new SearchActivity(_time, _meters);
  }

  public void Dispose()
  {
    _activity.Dispose();
    _meters.Dispose();
  }

  [Fact]
  public async Task InvokeAsync_Ok_RecordsASuccessWithTheElapsedTime()
  {
    object? result = await InvokeAsync(Answer(Results.Ok("x")));

    Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    Assert.Equal(new SearchLayerTotals(1, 0, 25), Recorded().Searches.Requests);
  }

  [Fact]
  public async Task InvokeAsync_ResultWithoutAStatusCode_CountsAs200()
  {
    await InvokeAsync(Answer("plain"));

    Assert.Equal(new SearchLayerTotals(1, 0, 25), Recorded().Searches.Requests);
  }

  [Fact]
  public async Task InvokeAsync_ServerErrorResult_RecordsAFailure()
  {
    await InvokeAsync(Answer(Results.Problem("x", statusCode: StatusCodes.Status500InternalServerError)));

    Assert.Equal(new SearchLayerTotals(0, 1, 0), Recorded().Searches.Requests);
  }

  [Fact]
  public async Task InvokeAsync_Exception_RecordsAFailureAndRethrows()
  {
    HttpRequestException thrown = new("OpenSearch is down");

    HttpRequestException caught = await Assert.ThrowsAsync<HttpRequestException>(() => InvokeAsync(_ => throw thrown));

    Assert.Same(thrown, caught);
    Assert.Equal(new SearchLayerTotals(0, 1, 0), Recorded().Searches.Requests);
  }

  [Theory]
  [InlineData(StatusCodes.Status400BadRequest)]
  [InlineData(StatusCodes.Status403Forbidden)]
  [InlineData(StatusCodes.Status404NotFound)]
  public async Task InvokeAsync_ClientErrorResult_RecordsNothing(int statusCode)
  {
    await InvokeAsync(Answer(Results.Problem("x", statusCode: statusCode)));

    Assert.Equal(SearchLayerTotals.Zero, Recorded().Searches.Requests);
  }

  [Fact]
  public async Task InvokeAsync_RequestAborted_RecordsNothing()
  {
    await InvokeAsync(Answer(Results.Ok()), isAborted: true);
    await Assert.ThrowsAsync<OperationCanceledException>(() => InvokeAsync(_ => throw new OperationCanceledException(), isAborted: true));

    Assert.Equal(SearchLayerTotals.Zero, Recorded().Searches.Requests);
  }

  [Fact]
  public async Task SearchEndpoints_OneRequestEach_RecordTheirKind()
  {
    _factory.Search.Reset();
    _factory.Search
      .Setup(s => s.SearchSheetsAsync(It.IsAny<SheetSearchRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(SheetSearchResult.Empty);
    _factory.Search
      .Setup(s => s.FindSimilarAsync(It.IsAny<SimilarSearchRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(SheetSearchResult.Empty);
    _factory.Search
      .Setup(s => s.GetFacetsAsync(It.IsAny<SheetFacetRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(SheetFacetResult.Empty(HistogramInterval.Day));
    Identity bundleId = await SeedBundleAsync();
    List<string?> kinds = [];
    using (MeterListener listener = ListenForKinds(kinds))
    using (WebApplicationFactory<Program> factory = WithActivity())
    {
      Assert.Equal(HttpStatusCode.OK, await GetAsync(factory, "/api/search?q=invoice"));
      Assert.Equal(HttpStatusCode.OK, await GetAsync(factory, "/api/search/facets?q=invoice"));
      Assert.Equal(HttpStatusCode.OK, await GetAsync(factory, "/api/bundles/" + bundleId.Value.ToString("D") + "/similar"));
      Assert.Equal(HttpStatusCode.BadRequest, await GetAsync(factory, "/api/search?limit=0"));
    }

    Assert.Equal(["search", "facets", "similar"], kinds);
    SearchActivityBucket recorded = Recorded();
    Assert.Equal((2, 1), (recorded.Searches.Requests.Count, recorded.FilterCounts.Requests.Count));
  }

  private static EndpointFilterDelegate Answer(object? result) => _ => ValueTask.FromResult(result);

  // Runs the filter around an endpoint that takes 25 ms.
  private async Task<object?> InvokeAsync(EndpointFilterDelegate endpoint, bool isAborted = false)
  {
    DefaultHttpContext http = new() { RequestServices = new ActivityServices(_activity, _time), RequestAborted = new CancellationToken(isAborted) };
    return await new SearchActivityFilter(SearchCallKind.Search).InvokeAsync(
      EndpointFilterInvocationContext.Create(http),
      async context =>
      {
        _time.Advance(TimeSpan.FromMilliseconds(25));
        return await endpoint(context);
      });
  }

  // Adds the kind of every recorded API request, in order.
  private MeterListener ListenForKinds(List<string?> kinds)
  {
    MeterListener listener = new()
    {
      InstrumentPublished = (instrument, l) =>
      {
        if (ReferenceEquals(instrument.Meter.Scope, _meters) && instrument.Name == SearchActivity.RequestDurationName)
        {
          l.EnableMeasurementEvents(instrument);
        }
      },
    };
    listener.SetMeasurementEventCallback<double>((_, _, tags, _) => kinds.Add(new Dictionary<string, object?>(tags.ToArray())[SearchActivity.KindTag] as string));
    listener.Start();
    return listener;
  }

  // The bucket the test's calls fell in, once it is complete.
  private SearchActivityBucket Recorded()
  {
    _time.Advance(SearchActivity.BucketLength);
    return _activity.Read().Buckets[^1];
  }

  private WebApplicationFactory<Program> WithActivity() =>
    _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
      services.RemoveAll<SearchActivity>();
      services.AddSingleton(_activity);
    }));

  private async Task<HttpStatusCode> GetAsync(WebApplicationFactory<Program> factory, string path)
  {
    using (HttpRequestMessage request = new(HttpMethod.Get, path))
    {
      request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims()));
      return (await factory.CreateClient().SendAsync(request, TestContext.Current.CancellationToken)).StatusCode;
    }
  }

  private async Task<Identity> SeedBundleAsync()
  {
    DateTimeOffset uploadedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());
    string contentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken), uploadedAt, _factory.DevUserId);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.SourceFiles.Add(SourceFile.CreateOriginal(sourceFileId, "blob-" + sourceFileId, "Report.pdf", ContentTypes.Pdf, 100, contentHash, 1));
      db.Bundles.Add(bundle);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, _factory.DevUserToken, AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      db.Sheets.Add(Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, 1024, sourceFileId, 0, uploadedAt, _factory.DevUserId));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return bundle.Id;
  }

  private sealed class ActivityServices(SearchActivity activity, TimeProvider time) : IServiceProvider
  {
    public object? GetService(Type serviceType) =>
      serviceType == typeof(SearchActivity) ? activity : serviceType == typeof(TimeProvider) ? time : null;
  }
}