using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Moq;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

public sealed class SimilarEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private readonly ScriniumApiFactory _factory;

  public SimilarEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
    _factory.Search.Reset();
  }

  [Fact]
  public async Task GetSimilar_NoToken_Returns401()
  {
    HttpResponseMessage response = await GetAsync(PathFor(Guid.NewGuid()), token: null);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task GetSimilar_BundleTheCallerCannotSee_Returns404AndDoesNotSearch()
  {
    (Identity bundleId, _) = await SeedBundleAsync(_factory.OtherUserToken, 1024);

    HttpResponseMessage response = await GetAsync(PathFor(bundleId.Value), DevUserToken());

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    VerifyNotSearched();
  }

  [Fact]
  public async Task GetSimilar_UnknownBundle_Returns404()
  {
    HttpResponseMessage response = await GetAsync(PathFor(Guid.NewGuid()), DevUserToken());

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Theory]
  [InlineData("0")]
  [InlineData("51")]
  [InlineData("ten")]
  [InlineData("-1")]
  public async Task GetSimilar_BadLimit_Returns400AndDoesNotSearch(string limit)
  {
    (Identity bundleId, _) = await SeedBundleAsync(_factory.DevUserToken, 1024);

    HttpResponseMessage response = await GetAsync(PathFor(bundleId.Value) + "?limit=" + Uri.EscapeDataString(limit), DevUserToken());

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    VerifyNotSearched();
  }

  [Fact]
  public async Task GetSimilar_VisibleBundle_SearchesItsFirstPagesWithTheCallersTokensAndDefaultLimit()
  {
    long[] positions = Enumerable.Range(1, SimilarEndpoints.MaxComparedPages + 5).Select(i => (long)i * 1024).ToArray();
    (Identity bundleId, Identity[] sheetIds) = await SeedBundleAsync(_factory.DevUserToken, positions);
    SimilarSearchRequest? asked = null;
    string[] tokens = [];
    _factory.Search
      .Setup(s => s.FindSimilarAsync(It.IsAny<SimilarSearchRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
      .Callback<SimilarSearchRequest, IEnumerable<string>, CancellationToken>((request, t, _) =>
      {
        asked = request;
        tokens = t.ToArray();
      })
      .ReturnsAsync(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(PathFor(bundleId.Value), DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.NotNull(asked);
    Assert.Equal(bundleId, asked.BundleId);
    Assert.Equal(sheetIds.Take(SimilarEndpoints.MaxComparedPages), asked.SheetIds);
    Assert.Equal(SimilarEndpoints.DefaultLimit, asked.Limit);
    Assert.Equal(_factory.DevUserCallerTokens().Order(StringComparer.Ordinal), tokens.Order(StringComparer.Ordinal));
  }

  [Fact]
  public async Task GetSimilar_Hits_ReturnsThemWithPageNumbersAndTheLimitAsked()
  {
    (Identity bundleId, _) = await SeedBundleAsync(_factory.DevUserToken, 1024);
    (Identity otherBundleId, Identity[] otherSheets) = await SeedBundleAsync(_factory.DevUserToken, 1024, 2048);
    int limit = 0;
    _factory.Search
      .Setup(s => s.FindSimilarAsync(It.IsAny<SimilarSearchRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
      .Callback<SimilarSearchRequest, IEnumerable<string>, CancellationToken>((request, _, _) => limit = request.Limit)
      .ReturnsAsync(new SheetSearchResult(1, [new SheetSearchHit(otherSheets[1], otherBundleId, 2048, 10500, "Lease.pdf", ContentTypes.Pdf)]));

    HttpResponseMessage response = await GetAsync(PathFor(bundleId.Value) + "?limit=5", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(5, limit);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      Assert.Equal(bundleId.Value, body.RootElement.GetProperty("bundleId").GetGuid());
      JsonElement hit = Assert.Single(body.RootElement.GetProperty("hits").EnumerateArray());
      Assert.Equal(otherBundleId.Value, hit.GetProperty("bundleId").GetGuid());
      Assert.Equal(otherSheets[1].Value, hit.GetProperty("sheetId").GetGuid());
      Assert.Equal(2, hit.GetProperty("pageNumber").GetInt32());
      Assert.Equal(10500, hit.GetProperty("documentNumber").GetInt64());
      Assert.Equal("Lease.pdf", hit.GetProperty("fileName").GetString());
    }
  }

  [Theory]
  [InlineData(null, SimilarEndpoints.DefaultLimit)]
  [InlineData("", SimilarEndpoints.DefaultLimit)]
  [InlineData("1", 1)]
  [InlineData("50", 50)]
  public void ParseLimit_ValidOrMissing_ReturnsTheLimit(string? value, int expected)
  {
    Assert.Equal(expected, SimilarEndpoints.ParseLimit(value));
  }

  [Theory]
  [InlineData("0")]
  [InlineData("51")]
  [InlineData("+5")]
  [InlineData("5.0")]
  public void ParseLimit_Invalid_ReturnsNull(string value)
  {
    Assert.Null(SimilarEndpoints.ParseLimit(value));
  }

  private static string PathFor(Guid bundleId) => "/api/bundles/" + bundleId.ToString("D") + "/similar";

  private string DevUserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  // A bundle with one sheet per position, granted to the given token.
  private async Task<(Identity BundleId, Identity[] SheetIds)> SeedBundleAsync(string aclToken, params long[] positions)
  {
    DateTimeOffset uploadedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());
    string contentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    long documentNumber = await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), documentNumber, uploadedAt, _factory.DevUserId);
    Sheet[] sheets = positions
      .Select((position, index) => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, position, sourceFileId, index, uploadedAt, _factory.DevUserId))
      .ToArray();
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.SourceFiles.Add(SourceFile.CreateOriginal(sourceFileId, "blob-" + sourceFileId, "Report.pdf", ContentTypes.Pdf, 100, contentHash, positions.Length));
      db.Bundles.Add(bundle);
      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, aclToken, AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      db.Sheets.AddRange(sheets);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return (bundle.Id, sheets.Select(s => s.Id).ToArray());
  }

  private void VerifyNotSearched()
  {
    _factory.Search.Verify(
      s => s.FindSimilarAsync(It.IsAny<SimilarSearchRequest>(), It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()),
      Times.Never);
  }

  private async Task<HttpResponseMessage> GetAsync(string pathAndQuery, string? token)
  {
    HttpClient client = _factory.CreateClient();
    using (HttpRequestMessage request = new(HttpMethod.Get, pathAndQuery))
    {
      if (token is not null)
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      }

      return await client.SendAsync(request);
    }
  }
}