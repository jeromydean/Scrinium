using System.Net;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// SEARCH-19: the preview's Similar tab reads GET /api/bundles/{id}/similar.
public sealed class ScriniumApiClientSimilarTests
{
  private static readonly Uri Api = new("http://api.test/");
  private static readonly Guid BundleGuid = Guid.Parse("55555555-5555-5555-5555-555555555555");

  [Fact]
  public async Task GetSimilarAsync_Answer_GetsTheSimilarPathWithTheLimitAndParsesTheHits()
  {
    RecordingHttpMessageHandler handler = new("""
      {"bundleId":"55555555-5555-5555-5555-555555555555","hits":[{"sheetId":"66666666-6666-6666-6666-666666666666",
       "bundleId":"77777777-7777-7777-7777-777777777777","pageNumber":2,"documentNumber":10500,"fileName":"Lease.pdf","contentType":"application/pdf"}]}
      """);

    SimilarDocuments similar = await CreateClient(handler).GetSimilarAsync(BundleGuid, 12, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("http://api.test/api/bundles/55555555-5555-5555-5555-555555555555/similar?limit=12", uri.ToString());
    Assert.Equal(BundleGuid, similar.BundleId);
    SearchHit hit = Assert.Single(similar.Hits);
    Assert.Equal(Guid.Parse("77777777-7777-7777-7777-777777777777"), hit.BundleId);
    Assert.Equal(2, hit.PageNumber);
    Assert.Equal(10500, hit.DocumentNumber);
    Assert.Equal("Lease.pdf", hit.FileName);
  }

  [Fact]
  public async Task GetSimilarAsync_AnswerWithoutHits_ThrowsScriniumApiException()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"bundleId":"55555555-5555-5555-5555-555555555555"}"""));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetSimilarAsync(BundleGuid, 10, TestContext.Current.CancellationToken));

    Assert.Equal("The API's answer could not be read.", ex.Message);
  }

  [Fact]
  public async Task GetSimilarAsync_NotFound_ThrowsWithTheStatusCode()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"detail":"The bundle was not found."}""", HttpStatusCode.NotFound));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetSimilarAsync(BundleGuid, 10, TestContext.Current.CancellationToken));

    Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(51)]
  public async Task GetSimilarAsync_LimitOutOfRange_ThrowsArgumentOutOfRangeException(int limit)
  {
    RecordingHttpMessageHandler handler = new("{}");

    await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CreateClient(handler).GetSimilarAsync(BundleGuid, limit, TestContext.Current.CancellationToken));
    Assert.Empty(handler.Requests);
  }

  private static ScriniumApiClient CreateClient(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero)));
}