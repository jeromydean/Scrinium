using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Moq;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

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
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 1);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.RootId), token: null);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task GetSheets_ValidTokenWithoutIdRoleOrDepartmentClaims_Returns403()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 1);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.RootId), TokenWithoutAccessClaims());

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
  }

  [Fact]
  public async Task GetSheets_DevUsersOwnBundle_Returns200WithRootThenChildrenAsPlainGuidStrings()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 2);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.RootId), DevUserJwt());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      JsonElement root = body.RootElement;
      Assert.Equal(JsonValueKind.String, root.GetProperty("bundleId").ValueKind);
      Assert.Equal(bundle.RootId.Value, root.GetProperty("bundleId").GetGuid());
      Assert.Equal(bundle.DocumentNumber, root.GetProperty("documentNumber").GetInt64());
      Assert.False(root.TryGetProperty("name", out _));
      Assert.Collection(
        root.GetProperty("sheets").EnumerateArray(),
        sheet => AssertSheet(sheet, bundle.RootId, 0),
        sheet => AssertSheet(sheet, bundle.ChildIds[0], 1),
        sheet => AssertSheet(sheet, bundle.ChildIds[1], 2));
    }
  }

  [Fact]
  public async Task GetSheets_AnotherUsersBundle_Returns404()
  {
    SeededBundle bundle = await SeedBundleAsync("Secret.pdf", "user_someone-else", childCount: 1);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.RootId), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.BundleNotFoundDetail);
  }

  [Fact]
  public async Task GetSheets_UnknownId_Returns404WithSameDetailAsNoAccess()
  {
    HttpResponseMessage response = await GetAsync(SheetsPath(Identity.FromGuid(Guid.NewGuid())), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.BundleNotFoundDetail);
  }

  [Fact]
  public async Task GetSheets_ChildIdOfOwnBundle_Returns404WithNotABundleDetail()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 1);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.ChildIds[0]), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.NotABundleDetail);
  }

  [Fact]
  public async Task GetSheets_ChildIdOfAnotherUsersBundle_Returns404WithPlainDetail()
  {
    SeededBundle bundle = await SeedBundleAsync("Secret.pdf", "user_someone-else", childCount: 1);

    HttpResponseMessage response = await GetAsync(SheetsPath(bundle.ChildIds[0]), DevUserJwt());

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
  public async Task GetRendition_OwnRootSheet_Returns200WithStoredBytesContentTypeAndCacheControl(string kindText, RenditionKind kind, string contentType)
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 0);
    byte[] bytes = SetupBlob(RenditionKeys.For(bundle.SourceFileId, 0, kind), contentType);

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.RootId, kindText), DevUserJwt());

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
  public async Task GetRendition_ChildSheetOfOwnBundle_Returns200ThroughRootsAcl()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 2);
    byte[] bytes = SetupBlob(RenditionKeys.For(bundle.SourceFileId, 2, RenditionKind.Page), "application/pdf");

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.ChildIds[1], "page"), DevUserJwt());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetRendition_UnknownKind_Returns400ListingAllowedNames()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 0);

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.RootId, "original"), DevUserJwt());

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    string detail = await ReadDetailAsync(response);
    Assert.Contains("page", detail, StringComparison.Ordinal);
    Assert.Contains("preview", detail, StringComparison.Ordinal);
    Assert.Contains("thumbnail", detail, StringComparison.Ordinal);
  }

  [Fact]
  public async Task GetRendition_ValidTokenWithoutIdRoleOrDepartmentClaims_Returns403()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 0);

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.RootId, "page"), TokenWithoutAccessClaims());

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
  }

  [Fact]
  public async Task GetRendition_AnotherUsersSheet_Returns404WithoutOpeningBlob()
  {
    SeededBundle bundle = await SeedBundleAsync("Secret.pdf", "user_someone-else", childCount: 1);
    string rootKey = RenditionKeys.For(bundle.SourceFileId, 0, RenditionKind.Page);
    string childKey = RenditionKeys.For(bundle.SourceFileId, 1, RenditionKind.Page);
    SetupBlob(rootKey, "application/pdf");
    SetupBlob(childKey, "application/pdf");

    HttpResponseMessage rootResponse = await GetAsync(RenditionPath(bundle.RootId, "page"), DevUserJwt());
    HttpResponseMessage childResponse = await GetAsync(RenditionPath(bundle.ChildIds[0], "page"), DevUserJwt());

    await AssertProblemAsync(rootResponse, HttpStatusCode.NotFound, BundleEndpoints.SheetNotFoundDetail);
    await AssertProblemAsync(childResponse, HttpStatusCode.NotFound, BundleEndpoints.SheetNotFoundDetail);
    _factory.Storage.Verify(s => s.OpenBlobAsync(rootKey, It.IsAny<CancellationToken>()), Times.Never);
    _factory.Storage.Verify(s => s.OpenBlobAsync(childKey, It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task GetRendition_UnknownSheet_Returns404()
  {
    HttpResponseMessage response = await GetAsync(RenditionPath(Identity.FromGuid(Guid.NewGuid()), "page"), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.SheetNotFoundDetail);
  }

  [Fact]
  public async Task GetRendition_BlobMissing_Returns404WithRenditionMissingDetail()
  {
    SeededBundle bundle = await SeedBundleAsync("Invoice.pdf", DevUserToken, childCount: 0);
    _factory.Storage
      .Setup(s => s.OpenBlobAsync(RenditionKeys.For(bundle.SourceFileId, 0, RenditionKind.Preview), It.IsAny<CancellationToken>()))
      .ReturnsAsync((StoredBlob?)null);

    HttpResponseMessage response = await GetAsync(RenditionPath(bundle.RootId, "preview"), DevUserJwt());

    await AssertProblemAsync(response, HttpStatusCode.NotFound, BundleEndpoints.RenditionMissingDetail);
  }

  private static void AssertSheet(JsonElement sheet, Identity expectedId, int expectedSequenceNumber)
  {
    Assert.Equal(JsonValueKind.String, sheet.GetProperty("sheetId").ValueKind);
    Assert.Equal(expectedId.Value, sheet.GetProperty("sheetId").GetGuid());
    Assert.Equal(expectedSequenceNumber, sheet.GetProperty("sequenceNumber").GetInt32());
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

  // Seeds a source file, a root sheet with one ACL row, and children at sequence numbers (and pages) 1..childCount.
  private async Task<SeededBundle> SeedBundleAsync(string name, string aclToken, int childCount)
  {
    Identity sourceFileId = Identity.FromGuid(Guid.NewGuid());
    string contentHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    SourceFile sourceFile = SourceFile.CreateOriginal(sourceFileId, "blob-" + sourceFileId, name, ContentTypes.Pdf, 100, contentHash, childCount + 1);
    long documentNumber = await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken);
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), documentNumber, sourceFileId, 0, UploadedAt, TestTokens.DevUserSubject);
    List<Sheet> children = Enumerable.Range(1, childCount)
      .Select(i => Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, i, sourceFileId, i, UploadedAt, TestTokens.DevUserSubject))
      .ToList();

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.SourceFiles.Add(sourceFile);
      db.Sheets.Add(root);

      // Added in reverse so the response order can only come from SequenceNumber.
      foreach (Sheet child in Enumerable.Reverse(children))
      {
        db.Sheets.Add(child);
      }

      db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), root.Id, aclToken));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return new SeededBundle(root.Id, documentNumber, sourceFileId, children.Select(c => c.Id).ToList());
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

  private sealed record SeededBundle(Identity RootId, long DocumentNumber, Identity SourceFileId, IReadOnlyList<Identity> ChildIds);
}