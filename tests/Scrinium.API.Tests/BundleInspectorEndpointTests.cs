using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Scrinium.API.Endpoints;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// UI-14: GET /api/bundles/{id}, GET /api/bundles/{id}/metadata and GET /api/sheets/{id}/text.
public sealed class BundleInspectorEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private string DevUserToken => _factory.DevUserToken;
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
  private string[] SharedAcl => [DevUserToken, "g_clerk", "g_audit", "r_finance", "u_someone-else", "dept_legacy"];
  private string[] OwnAcl => [DevUserToken];
  private static readonly string[] OtherAcl = ["user_someone-else"];

  private readonly ScriniumApiFactory _factory;

  public BundleInspectorEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task GetDetails_OwnBundle_Returns200WithFactsFilesTextCountsAndAccessCounts()
  {
    Seeded seeded = await SeedAsync(_factory.DevUserId, SharedAcl, [("title", "Lease agreement"), ("author", "Example Author")]);

    using JsonDocument body = await GetJsonAsync(DetailsPath(seeded.BundleId));

    JsonElement root = body.RootElement;
    Assert.Equal(seeded.BundleId.Value, root.GetProperty("bundleId").GetGuid());
    Assert.Equal(seeded.DocumentNumber, root.GetProperty("documentNumber").GetInt64());
    Assert.Equal("Lease agreement", root.GetProperty("fileTitle").GetString());
    Assert.Equal("Lease agreement", root.GetProperty("displayTitle").GetString());
    Assert.Equal(CreatedAt, root.GetProperty("createdAt").GetDateTimeOffset());
    Assert.Equal(PersonRelation.You, root.GetProperty("createdBy").GetString());
    Assert.Equal(3, root.GetProperty("pageCount").GetInt32());
    JsonElement file = Assert.Single(root.GetProperty("files").EnumerateArray());
    Assert.Equal(seeded.SourceFileId.Value, file.GetProperty("fileId").GetGuid());
    Assert.Equal("Lease.pdf", file.GetProperty("fileName").GetString());
    Assert.Equal(ContentTypes.Pdf, file.GetProperty("contentType").GetString());
    Assert.Equal(2048, file.GetProperty("sizeBytes").GetInt64());
    Assert.Equal(3, file.GetProperty("pageCount").GetInt32());
    JsonElement text = root.GetProperty("text");
    Assert.Equal((1, 1, 1), (text.GetProperty("textLayer").GetInt32(), text.GetProperty("ocr").GetInt32(), text.GetProperty("pending").GetInt32()));
    JsonElement access = root.GetProperty("access");
    Assert.Equal(
      (2, 2, 1, 1),
      (access.GetProperty("people").GetInt32(), access.GetProperty("groups").GetInt32(), access.GetProperty("roles").GetInt32(), access.GetProperty("other").GetInt32()));
  }

  [Fact]
  public async Task GetDetails_AnyBundle_BodyHoldsNoTokenValuesOrSubjectsAndTheCreatorOnlyAsPrincipalId()
  {
    Identity creator = Identity.FromGuid(Guid.NewGuid());
    Seeded seeded = await SeedAsync(creator, SharedAcl, []);

    string body = await GetStringAsync(DetailsPath(seeded.BundleId));

    Assert.DoesNotContain("r_", body, StringComparison.Ordinal);
    Assert.DoesNotContain("g_", body, StringComparison.Ordinal);
    Assert.DoesNotContain("u_", body, StringComparison.Ordinal);
    Assert.DoesNotContain("dept_", body, StringComparison.Ordinal);
    Assert.DoesNotContain("clerk", body, StringComparison.Ordinal);
    Assert.DoesNotContain("finance", body, StringComparison.Ordinal);
    // The creator's principal id is there once, for the Uploaded by filter (UI-46), and nowhere else.
    Assert.Equal(2, body.Split(creator.Value.ToString()).Length);
    Assert.Contains("\"createdById\":\"" + creator.Value + "\"", body, StringComparison.Ordinal);
    Assert.DoesNotContain(_factory.DevUserId.Value.ToString(), body, StringComparison.Ordinal);
    Assert.DoesNotContain(TestTokens.DevUserSubject, body, StringComparison.Ordinal);
  }

  [Fact]
  public async Task GetDetails_BundleCreatedBySomeoneElse_SaysSomeoneElse()
  {
    Seeded seeded = await SeedAsync(_factory.OtherUserId, OwnAcl, []);

    using JsonDocument body = await GetJsonAsync(DetailsPath(seeded.BundleId));

    Assert.Equal(PersonRelation.SomeoneElse, body.RootElement.GetProperty("createdBy").GetString());
    Assert.Equal(_factory.OtherUserId.Value, body.RootElement.GetProperty("createdById").GetGuid());
    Assert.Equal("other", body.RootElement.GetProperty("createdByName").GetString());
  }

  [Fact]
  public async Task GetDetails_FileWithoutTitle_DisplaysNumberAndFileName()
  {
    Seeded seeded = await SeedAsync(_factory.DevUserId, OwnAcl, [("author", "Example Author")]);

    using JsonDocument body = await GetJsonAsync(DetailsPath(seeded.BundleId));

    Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("fileTitle").ValueKind);
    Assert.Equal("Document " + seeded.DocumentNumber + " · Lease.pdf", body.RootElement.GetProperty("displayTitle").GetString());
  }

  [Theory]
  [InlineData("details")]
  [InlineData("metadata")]
  public async Task BundleReads_BundleWithoutCallerTokens_Return404(string read)
  {
    Seeded seeded = await SeedAsync(_factory.OtherUserId, OtherAcl, [("title", "Secret")]);
    string path = read == "details" ? DetailsPath(seeded.BundleId) : MetadataPath(seeded.BundleId);

    HttpResponseMessage response = await GetAsync(path, DevUserJwt());

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    Assert.Equal(BundleEndpoints.BundleNotFoundDetail, await ReadDetailAsync(response));
  }

  [Fact]
  public async Task GetDetails_NoToken_Returns401()
  {
    Seeded seeded = await SeedAsync(_factory.DevUserId, OwnAcl, []);

    HttpResponseMessage response = await GetAsync(DetailsPath(seeded.BundleId), token: null);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task GetMetadata_OwnBundle_ReturnsTheFilesPairsInStoredOrder()
  {
    Seeded seeded = await SeedAsync(_factory.DevUserId, OwnAcl, [("title", "Lease agreement"), ("keyword", "b"), ("keyword", "a"), ("pdf.producer", "Example Writer")]);

    using JsonDocument body = await GetJsonAsync(MetadataPath(seeded.BundleId));

    Assert.Equal(seeded.BundleId.Value, body.RootElement.GetProperty("bundleId").GetGuid());
    JsonElement file = Assert.Single(body.RootElement.GetProperty("files").EnumerateArray());
    Assert.Equal(seeded.SourceFileId.Value, file.GetProperty("fileId").GetGuid());
    Assert.Equal("Lease.pdf", file.GetProperty("fileName").GetString());
    Assert.Equal(
      [("title", "Lease agreement"), ("keyword", "b"), ("keyword", "a"), ("pdf.producer", "Example Writer")],
      file.GetProperty("entries").EnumerateArray().Select(e => (e.GetProperty("key").GetString(), e.GetProperty("value").GetString())));
  }

  [Fact]
  public async Task GetMetadata_ConvertedFile_ReadsThePairsFromItsOriginal()
  {
    Seeded seeded = await SeedConversionAsync([("title", "Letter")]);

    using JsonDocument body = await GetJsonAsync(MetadataPath(seeded.BundleId));

    JsonElement file = Assert.Single(body.RootElement.GetProperty("files").EnumerateArray());
    Assert.Equal(seeded.SourceFileId.Value, file.GetProperty("fileId").GetGuid());
    Assert.Equal("Letter.docx", file.GetProperty("fileName").GetString());
    Assert.Equal("Letter", Assert.Single(file.GetProperty("entries").EnumerateArray()).GetProperty("value").GetString());
  }

  [Theory]
  [InlineData(0, "Typed words", "text_layer")]
  [InlineData(1, "Scanned words", "ocr")]
  public async Task GetSheetText_ExtractedPage_ReturnsTextAndSource(int page, string expectedText, string expectedSource)
  {
    Seeded seeded = await SeedAsync(_factory.DevUserId, OwnAcl, []);

    using JsonDocument body = await GetJsonAsync(TextPath(seeded.SheetIds[page]));

    Assert.Equal(seeded.SheetIds[page].Value, body.RootElement.GetProperty("sheetId").GetGuid());
    Assert.Equal(expectedText, body.RootElement.GetProperty("text").GetString());
    Assert.Equal(expectedSource, body.RootElement.GetProperty("source").GetString());
  }

  [Fact]
  public async Task GetSheetText_PageWithABarcode_ReturnsItsTypeValueAndCorners()
  {
    Seeded seeded = await SeedAsync(_factory.DevUserId, OwnAcl, []);
    BarcodeCorners corners = new(new(0.1, 0.2), new(0.3, 0.2), new(0.3, 0.4), new(0.1, 0.4));
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.PageBarcodes.Add(PageBarcode.Create(seeded.SourceFileId, 0, 0, BarcodeType.DataMatrix, "Lot|77 A", corners));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    using JsonDocument body = await GetJsonAsync(TextPath(seeded.SheetIds[0]));
    using JsonDocument otherPage = await GetJsonAsync(TextPath(seeded.SheetIds[1]));

    JsonElement barcode = Assert.Single(body.RootElement.GetProperty("barcodes").EnumerateArray());
    Assert.Equal(("data_matrix", "Lot|77 A"), (barcode.GetProperty("type").GetString(), barcode.GetProperty("value").GetString()));
    Assert.Equal(
      """{"topLeft":{"x":0.1,"y":0.2},"topRight":{"x":0.3,"y":0.2},"bottomRight":{"x":0.3,"y":0.4},"bottomLeft":{"x":0.1,"y":0.4}}""",
      barcode.GetProperty("corners").GetRawText());
    Assert.Empty(otherPage.RootElement.GetProperty("barcodes").EnumerateArray());
  }

  [Fact]
  public async Task GetSheetText_PageNotExtractedYet_ReturnsPendingWithNullText()
  {
    Seeded seeded = await SeedAsync(_factory.DevUserId, OwnAcl, []);

    using JsonDocument body = await GetJsonAsync(TextPath(seeded.SheetIds[2]));

    Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("text").ValueKind);
    Assert.Equal(PageTextSources.Pending, body.RootElement.GetProperty("source").GetString());
  }

  [Fact]
  public async Task GetSheetText_SheetOfABundleWithoutCallerTokens_Returns404()
  {
    Seeded seeded = await SeedAsync(_factory.OtherUserId, OtherAcl, []);

    HttpResponseMessage response = await GetAsync(TextPath(seeded.SheetIds[0]), DevUserJwt());

    Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    Assert.Equal(BundleEndpoints.SheetNotFoundDetail, await ReadDetailAsync(response));
  }

  private static string DetailsPath(Identity bundleId) => "/api/bundles/" + Uri.EscapeDataString(bundleId.ToString());

  private static string MetadataPath(Identity bundleId) => "/api/bundles/" + Uri.EscapeDataString(bundleId.ToString()) + "/metadata";

  private static string TextPath(Identity sheetId) => "/api/sheets/" + Uri.EscapeDataString(sheetId.ToString()) + "/text";

  private static string NewHash() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

  private string DevUserJwt() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private async Task<JsonDocument> GetJsonAsync(string path) => JsonDocument.Parse(await GetStringAsync(path));

  private async Task<string> GetStringAsync(string path)
  {
    HttpResponseMessage response = await GetAsync(path, DevUserJwt());
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
  }

  private static async Task<string> ReadDetailAsync(HttpResponseMessage response)
  {
    using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    return body.RootElement.GetProperty("detail").GetString() ?? string.Empty;
  }

  // A bundle of one 3-page PDF: page 1 has text-layer text, page 2 OCR text, page 3 no text yet.
  private async Task<Seeded> SeedAsync(Identity createdBy, string[] aclTokens, (string Key, string Value)[] metadata)
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid(), "Lease.pdf", ContentTypes.Pdf, 2048, NewHash(), 3);
    Seeded seeded = await SeedBundleAsync(createdBy, aclTokens, file, file, pages: 3, metadata);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.PageTexts.Add(PageText.Create(file.Id, 0, "Typed words", PageTextSource.TextLayer));
      db.PageTexts.Add(PageText.Create(file.Id, 1, "Scanned words", PageTextSource.Ocr));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return seeded;
  }

  // A bundle of a DOCX converted to a 1-page PDF; the metadata is stored on the original.
  private async Task<Seeded> SeedConversionAsync((string Key, string Value)[] metadata)
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + Guid.NewGuid(), "Letter.docx", ContentTypes.Docx, 900, NewHash(), pageCount: null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-" + Guid.NewGuid(), 300, NewHash(), 1);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.SourceFiles.Add(original);
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return await SeedBundleAsync(_factory.DevUserId, OwnAcl, conversion, original, pages: 1, metadata);
  }

  private async Task<Seeded> SeedBundleAsync(Identity createdBy, string[] aclTokens, SourceFile pagesFile, SourceFile metadataFile, int pages, (string Key, string Value)[] metadata)
  {
    long documentNumber = await _factory.DocumentNumbers.NextAsync(TestContext.Current.CancellationToken);
    Bundle bundle = Bundle.Create(Identity.FromGuid(Guid.NewGuid()), documentNumber, CreatedAt, createdBy);
    List<Sheet> sheets = Enumerable.Range(0, pages)
      .Select(i => Sheet.Create(Identity.FromGuid(Guid.NewGuid()), bundle.Id, SheetPositions.First + (i * SheetPositions.Step), pagesFile.Id, i, CreatedAt, createdBy))
      .ToList();

    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      db.SourceFiles.Add(pagesFile);
      db.Bundles.Add(bundle);
      db.Sheets.AddRange(sheets);
      foreach (string token in aclTokens)
      {
        db.Acls.Add(new Acl(Identity.FromGuid(Guid.NewGuid()), bundle.Id, token, AccessLevel.Manage, AclSource.Person, DateTimeOffset.UnixEpoch, null));
      }

      db.SourceFileMetadata.AddRange(metadata.Select((p, i) => SourceFileMetadata.Create(metadataFile.Id, i, p.Key, p.Value)));
      await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    return new Seeded(bundle.Id, documentNumber, metadataFile.Id, sheets.Select(s => s.Id).ToList());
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

  private sealed record Seeded(Identity BundleId, long DocumentNumber, Identity SourceFileId, IReadOnlyList<Identity> SheetIds);
}