using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.API.Tests;

public sealed class BundleEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private static readonly string DevUserToken = "user_" + TestTokens.DevUserSubject;
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

  private readonly ScriniumApiFactory _factory;

  public BundleEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task GetSheets_NoToken_Returns401()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 2);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.BundleId), token: null);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task GetSheets_ValidTokenWithoutIdRoleOrDepartmentClaims_Returns403()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 2);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.BundleId), TokenWithoutAccessClaims());

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
  }

  [Fact]
  public async Task GetSheets_DevUsersOwnBundle_Returns200WithSheetsInPositionOrderAsPlainGuidStrings()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 3);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.BundleId), DevUserJwt());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      JsonElement root = body.RootElement;
      Assert.Equal(JsonValueKind.String, root.GetProperty("bundleId").ValueKind);
      Assert.Equal(bundle.BundleId.Value, root.GetProperty("bundleId").GetGuid());
      Assert.Equal(bundle.DocumentNumber, root.GetProperty("documentNumber").GetInt64());
      Assert.False(root.TryGetProperty("name", out _));
      Assert.Collection(
        root.GetProperty("sheets").EnumerateArray(),
        sheet => AssertSheet(sheet, bundle.SheetIds[0], 1),
        sheet => AssertSheet(sheet, bundle.SheetIds[1], 2),
        sheet => AssertSheet(sheet, bundle.SheetIds[2], 3));
    }
  }

  [Fact]
  public async Task GetSheets_AnotherUsersBundle_Returns404()
  {
    SeededBundle bundle = await SeedBundleAsync("Secret.pdf", "user_someone-else", sheetCount: 2);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.BundleId), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.BundleNotFoundDetail);
  }

  [Fact]
  public async Task GetSheets_UnknownId_Returns404WithSameDetailAsNoAccess()
  {
    HttpResponseMessage response = await GetAsync(SheetsPath(Identity.FromGuid(Guid.NewGuid())), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.BundleNotFoundDetail);
  }

  [Fact]
  public async Task GetSheets_SheetIdOfOwnBundle_Returns404WithBundleNotFoundDetail()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 2);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.SheetIds[1]), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.BundleNotFoundDetail);
  }

  [Fact]
  public async Task GetSheets_SheetIdOfAnotherUsersBundle_Returns404WithPlainDetail()
  {
    SeededBundle bundle = await SeedBundleAsync("Secret.pdf", "user_someone-else", sheetCount: 2);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.SheetIds[1]), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.BundleNotFoundDetail);
  }

  [Fact]
  public async Task GetSheets_NonGuidId_Returns404()
  {
    HttpResponseMessage response = await GetAsync("/api/bundles/not-a-guid/sheets", DevUserJwt());

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
  }

  [Theory]
  [InlineData("page", RenditionKind.Page, "application/pdf")]
  [InlineData("preview", RenditionKind.Preview, "image/png")]
  [InlineData("Thumbnail", RenditionKind.Thumbnail, "image/jpeg")]
  public async Task GetRendition_OwnFirstSheet_Returns200WithStoredBytesContentTypeAndCacheControl(string kindText, RenditionKind kind, string contentType)
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 1);
    byte[] bytes = SetupBlob(RenditionKeys.For(bundle.SourceFileId, 0, kind), contentType);

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.SheetIds[0], kindText), DevUserJwt());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
    Assert.Equal(bytes.Length, response.Content.Headers.ContentLength);
    Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    CacheControlHeaderValue? cacheControl = response.Headers.CacheControl;
    Assert.NotNull(cacheControl);
    Assert.True(cacheControl.Private);
    Assert.Equal(TimeSpan.FromSeconds(300), cacheControl.MaxAge);
  }

  [Fact]
  public async Task GetRendition_LaterSheetOfOwnBundle_Returns200ThroughTheBundlesAcl()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 3);
    byte[] bytes = SetupBlob(RenditionKeys.For(bundle.SourceFileId, 2, RenditionKind.Page), "application/pdf");

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.SheetIds[2], "page"), DevUserJwt());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetRendition_UnknownKind_Returns400ListingAllowedNames()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 1);

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.SheetIds[0], "original"), DevUserJwt());

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    string detail = await ReadDetailAsync(response);
    Assert.Contains("page", detail, StringComparison.Ordinal);
    Assert.Contains("preview", detail, StringComparison.Ordinal);
    Assert.Contains("thumbnail", detail, StringComparison.Ordinal);
  }

  [Fact]
  public async Task GetRendition_ValidTokenWithoutIdRoleOrDepartmentClaims_Returns403()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 1);

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.SheetIds[0], "page"), TokenWithoutAccessClaims());

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
  }

  [Fact]
  public async Task GetRendition_AnotherUsersSheet_Returns404WithoutOpeningBlob()
  {
    SeededBundle bundle = await SeedBundleAsync("Secret.pdf", "user_someone-else", sheetCount: 2);
    string firstKey = RenditionKeys.For(bundle.SourceFileId, 0, RenditionKind.Page);
    string laterKey = RenditionKeys.For(bundle.SourceFileId, 1, RenditionKind.Page);
    SetupBlob(firstKey, "application/pdf");
    SetupBlob(laterKey, "application/pdf");

    HttpResponseMessage firstResponse = await GetAsync(RenditionPath(bundle.SheetIds[0], "page"), DevUserJwt());
    HttpResponseMessage laterResponse = await GetAsync(RenditionPath(bundle.SheetIds[1], "page"), DevUserJwt());

    await AssertProblemAsync(firstResponse, HttpStatusCode.NotFound, BundleEndpoints.SheetNotFoundDetail);
    await AssertProblemAsync(laterResponse, HttpStatusCode.NotFound, BundleEndpoints.SheetNotFoundDetail);
    _factory.Storage.Verify(s => s.OpenBlobAsync(firstKey, It.IsAny<CancellationToken>()), Times.Never);
    _factory.Storage.Verify(s => s.OpenBlobAsync(laterKey, It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetRendition_UnknownSheet_Returns404()
  {
    HttpResponseMessage response = await GetAsync(RenditionPath(Identity.FromGuid(Guid.NewGuid()), "page"), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.SheetNotFoundDetail);
  }

  [Fact]
  public async Task GetRendition_BlobMissingForAReadyPage_Returns503WithRetryAfterAndQueuesOneRequestHoweverOftenAsked()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, sheetCount: 2);
    SetupMissingBlob(RenditionKeys.For(bundle.SourceFileId, 1, RenditionKind.Preview));

    HttpResponseMessage first = await GetAsync(RenditionPath(bundle.SheetIds[1], "preview"), DevUserJwt());
    HttpResponseMessage second = await GetAsync(RenditionPath(bundle.SheetIds[1], "preview"), DevUserJwt());

    Assert.Equal(TimeSpan.FromSeconds(2), first.Headers.RetryAfter?.Delta);
    Assert.True(first.Headers.CacheControl?.NoStore);
    await AssertProblemAsync(first, HttpStatusCode.ServiceUnavailable, BundleEndpoints.RenditionRenderingDetail);
    await AssertProblemAsync(second, HttpStatusCode.ServiceUnavailable, BundleEndpoints.RenditionRenderingDetail);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      RenditionRequest request = Assert.Single(await db.RenditionRequests.Where(r => r.SourceFileId == bundle.SourceFileId).ToListAsync(TestContext.Current.CancellationToken));
      Assert.Equal((1, RenditionKind.Preview, 0, (DateTime?)null), (request.SourceIndex, request.Kind, request.Attempts, request.FailedAt));
    }
  }

  [Fact]
  public async Task GetRendition_BlobMissingAndRenderingFailedForGood_Returns404AndAddsNoRequest()
  {
    SeededBundle bundle = await SeedBundleAsync("Broken.pdf", DevUserToken, sheetCount: 1);
    SetupMissingBlob(RenditionKeys.For(bundle.SourceFileId, 0, RenditionKind.Thumbnail));
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      RenditionRequestRepository requests = new(db, new FakeTimeProvider());
      await requests.AddIfMissingAsync(bundle.SourceFileId, 0, RenditionKind.Thumbnail, TestContext.Current.CancellationToken);
      await requests.ClaimAsync("test-worker", TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
      await requests.FailAsync(bundle.SourceFileId, "test-worker", "synthetic failure", TestContext.Current.CancellationToken);
    }

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.SheetIds[0], "thumbnail"), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.RenditionMissingDetail);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.NotNull(Assert.Single(await db.RenditionRequests.Where(r => r.SourceFileId == bundle.SourceFileId).ToListAsync(TestContext.Current.CancellationToken)).FailedAt);
    }
  }

  [Fact]
  public async Task GetRendition_BlobMissingWhileTheFileIsNotReady_Returns404AndAddsNoRequest()
  {
    SeededBundle bundle = await SeedBundleAsync("Pending.pdf", DevUserToken, sheetCount: 1, ready: false);
    SetupMissingBlob(RenditionKeys.For(bundle.SourceFileId, 0, RenditionKind.Page));

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.SheetIds[0], "page"), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.RenditionMissingDetail);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Assert.False(await db.RenditionRequests.AnyAsync(r => r.SourceFileId == bundle.SourceFileId, TestContext.Current.CancellationToken));
    }
  }

  private void SetupMissingBlob(string blobKey) =>
    _factory.Storage.Setup(s => s.OpenBlobAsync(blobKey, It.IsAny<CancellationToken>())).ReturnsAsync((StoredBlob?)null);

  private static void AssertSheet(JsonElement sheet, Identity expectedId, int expectedPageNumber)
  {
    Assert.Equal(JsonValueKind.String, sheet.GetProperty("sheetId").ValueKind);
    Assert.Equal(expectedId.Value, sheet.GetProperty("sheetId").GetGuid());
    Assert.Equal(expectedPageNumber, sheet.GetProperty("pageNumber").GetInt32());
    Assert.False(sheet.TryGetProperty("sequenceNumber", out _));
  }

  private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expectedStatus, string expectedDetail)
  {
    Assert.Equal(expectedStatus, response.StatusCode);
    Assert.Equal(expectedDetail, await ReadDetailAsync(response));
  }

  private static async Task<string> ReadDetailAsync(HttpResponseMessage response)
  {
    Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      return body.RootElement.GetProperty("detail").GetString() ?? string.Empty;
    }
  }

  private static string SheetsPath(Identity bundleId) => "/api/bundles/" + Uri.EscapeDataString(bundleId.ToString()) + "/sheets";

  private static string RenditionPath(Identity sheetId, string kind) =>
    "/api/sheets/" + Uri.EscapeDataString(sheetId.ToString()) + "/renditions/" + Uri.EscapeDataString(kind);

  private string DevUserJwt() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private string TokenWithoutAccessClaims()
  {
    Dictionary<string, object> claims = new()
    {
      ["aud"] = TestTokens.Audience,
      ["preferred_username"] = "service-without-identity",
    };
    return TestTokens.Create(_factory.SigningKey, claims);
  }

  // Each call stores fresh bytes under the key, so a test never sees another test's blob.
  private byte[] SetupBlob(string blobKey, string contentType)
  {
    byte[] bytes = Guid.NewGuid().ToByteArray();
    _factory.Storage
      .Setup(s => s.OpenBlobAsync(blobKey, It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => new StoredBlob(new MemoryStream(bytes), contentType, bytes.Length));
    return bytes;
  }

  // Seeds a source file, a bundle with one ACL row, and sheetCount sheets at sparse positions; sheet i shows page i of the file.
  private async Task<SeededBundle> SeedBundleAsync(string name, string aclToken, int sheetCount, bool ready = true)
  {
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());
    string contentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    // Ready with its page count, as after processing; or still pending, as while it is processed.
    SourceFile sourceFile = ready
      ? SourceFile.CreateOriginal(sourceFileId, "blob-" + sourceFileId, name, ContentTypes.Pdf, 100, contentHash, sheetCount)
      : SourceFile.CreateOriginal(sourceFileId, "blob-" + sourceFileId, name, ContentTypes.Pdf, 100, contentHash);
    long documentNumber = await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), documentNumber, UploadedAt, TestTokens.DevUserSubject);
    List<Sheet> sheets = Enumerable.Range(0, sheetCount)
      .Select(i => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First + (i * SheetPositions.Step), sourceFileId, i, UploadedAt, TestTokens.DevUserSubject))
      .ToList();

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.SourceFiles.Add(sourceFile);
      db.Bundles.Add(bundle);

      // Added in reverse so the response order can only come from Position.
      foreach (Sheet sheet in Enumerable.Reverse(sheets))
      {
        db.Sheets.Add(sheet);
      }

      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, aclToken));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return new SeededBundle(bundle.Id, documentNumber, sourceFileId, sheets.Select(c => c.Id).ToList());
  }

  private async Task<HttpResponseMessage> GetAsync(string path, string? token)
  {
    HttpClient client = _factory.CreateClient();
    using (HttpRequestMessage request = new(HttpMethod.Get, path))
    {
      if (token is not null)
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      }

      return await client.SendAsync(request);
    }
  }

  private sealed record SeededBundle(Identity BundleId, long DocumentNumber, Identity SourceFileId, IReadOnlyList<Identity> SheetIds);
}