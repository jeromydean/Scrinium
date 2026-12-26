using System.Net;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Client.Api;

namespace Scrinium.Client.Tests;

// UI-14: the inspector's three reads.
public sealed class ScriniumApiClientInspectorTests
{
  private static readonly Uri Api = new("http://api.test/");
  private static readonly Guid BundleGuid = Guid.Parse("55555555-5555-5555-5555-555555555555");
  private static readonly Guid SheetGuid = Guid.Parse("66666666-6666-6666-6666-666666666666");
  private static readonly Guid FileGuid = Guid.Parse("77777777-7777-7777-7777-777777777777");

  private const string DetailsJson = """
    {"bundleId":"55555555-5555-5555-5555-555555555555","documentNumber":10423,"fileTitle":"Lease agreement",
     "displayTitle":"Lease agreement","createdAt":"2026-12-19T09:00:00+00:00","createdBy":"you","pageCount":3,
     "files":[{"fileId":"77777777-7777-7777-7777-777777777777","fileName":"Lease.pdf","contentType":"application/pdf","sizeBytes":2048,"pageCount":3}],
     "text":{"textLayer":1,"ocr":1,"pending":1},"access":{"people":1,"groups":1,"roles":2,"other":0}}
    """;

  private const string MetadataJson = """
    {"bundleId":"55555555-5555-5555-5555-555555555555","files":[{"fileId":"77777777-7777-7777-7777-777777777777","fileName":"Lease.pdf",
     "entries":[{"key":"title","value":"Lease agreement"},{"key":"keyword","value":"a"}]}]}
    """;

  [Fact]
  public async Task GetBundleDetailsAsync_Answer_GetsTheBundlePathAndParsesEveryFact()
  {
    RecordingHttpMessageHandler handler = new(DetailsJson);

    BundleDetails details = await CreateClient(handler).GetBundleDetailsAsync(BundleGuid, TestContext.Current.CancellationToken);

    (HttpMethod method, Uri uri, _) = Assert.Single(handler.Requests);
    Assert.Equal(HttpMethod.Get, method);
    Assert.Equal("http://api.test/api/bundles/55555555-5555-5555-5555-555555555555", uri.ToString());
    Assert.Equal((BundleGuid, 10423L, "Lease agreement", "Lease agreement", 3), (details.BundleId, details.DocumentNumber, details.FileTitle, details.DisplayTitle, details.PageCount));
    Assert.Equal(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), details.CreatedAt);
    Assert.True(details.IsCreatedByYou);
    Assert.Equal(new BundleFile(FileGuid, "Lease.pdf", "application/pdf", 2048, 3), Assert.Single(details.Files));
    Assert.Equal(new PageTextCounts(1, 1, 1), details.Text);
    Assert.Equal(new AccessSummary(1, 1, 2, 0), details.Access);
  }

  [Theory]
  [InlineData("not json")]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555","documentNumber":0,"displayTitle":"x","createdBy":"you","files":[],"text":{},"access":{}}""")]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555","documentNumber":1,"createdBy":"you","files":[],"text":{},"access":{}}""")]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555","documentNumber":1,"displayTitle":"x","createdBy":"you","text":{},"access":{}}""")]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555","documentNumber":1,"displayTitle":"x","createdBy":"you","files":[],"access":{}}""")]
  public async Task GetBundleDetailsAsync_UnreadableAnswer_ThrowsScriniumApiException(string body)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(body));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetBundleDetailsAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("The API's answer could not be read.", ex.Message);
  }

  [Fact]
  public async Task GetBundleDetailsAsync_NotFound_ThrowsWithTheStatusCode()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"detail":"The bundle was not found."}""", HttpStatusCode.NotFound));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetBundleDetailsAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
  }

  [Fact]
  public async Task GetBundleDetailsAsync_ConnectionFails_ThrowsCannotBeReached()
  {
    ScriniumApiClient client = CreateClient(new ThrowingHttpMessageHandler(new HttpRequestException("connection refused")));

    ScriniumApiException ex = await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetBundleDetailsAsync(BundleGuid, TestContext.Current.CancellationToken));

    Assert.Equal("The API cannot be reached.", ex.Message);
  }

  [Fact]
  public async Task GetBundleMetadataAsync_Answer_GetsTheMetadataPathAndParsesPairsInOrder()
  {
    RecordingHttpMessageHandler handler = new(MetadataJson);

    BundleMetadata metadata = await CreateClient(handler).GetBundleMetadataAsync(BundleGuid, TestContext.Current.CancellationToken);

    Assert.Equal("http://api.test/api/bundles/55555555-5555-5555-5555-555555555555/metadata", Assert.Single(handler.Requests).Uri.ToString());
    FileMetadata file = Assert.Single(metadata.Files);
    Assert.Equal((FileGuid, "Lease.pdf"), (file.FileId, file.FileName));
    Assert.Equal([new MetadataPair("title", "Lease agreement"), new MetadataPair("keyword", "a")], file.Entries);
  }

  [Theory]
  [InlineData("""{"bundleId":"55555555-5555-5555-5555-555555555555"}""")]
  [InlineData("""{"files":[{"fileId":"77777777-7777-7777-7777-777777777777","fileName":"a.pdf"}]}""")]
  [InlineData("""{"files":[{"fileId":"77777777-7777-7777-7777-777777777777","fileName":"a.pdf","entries":[{"key":"title"}]}]}""")]
  public async Task GetBundleMetadataAsync_UnreadableAnswer_ThrowsScriniumApiException(string body)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(body));

    await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetBundleMetadataAsync(BundleGuid, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData("""{"sheetId":"66666666-6666-6666-6666-666666666666","text":"Scanned words","source":"ocr"}""", "Scanned words", "ocr")]
  [InlineData("""{"sheetId":"66666666-6666-6666-6666-666666666666","text":null,"source":"pending"}""", null, "pending")]
  public async Task GetSheetTextAsync_Answer_GetsTheTextPathAndParsesTextAndSource(string body, string? text, string source)
  {
    RecordingHttpMessageHandler handler = new(body);

    SheetText result = await CreateClient(handler).GetSheetTextAsync(SheetGuid, TestContext.Current.CancellationToken);

    Assert.Equal("http://api.test/api/sheets/66666666-6666-6666-6666-666666666666/text", Assert.Single(handler.Requests).Uri.ToString());
    Assert.Equal(new SheetText(SheetGuid, text, source), result);
  }

  [Fact]
  public async Task GetSheetTextAsync_AnswerWithoutSource_ThrowsScriniumApiException()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""{"sheetId":"66666666-6666-6666-6666-666666666666","text":"x"}"""));

    await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetSheetTextAsync(SheetGuid, TestContext.Current.CancellationToken));
  }

  private static ScriniumApiClient CreateClient(HttpMessageHandler handler) =>
    new(new HttpClient(handler) { BaseAddress = Api }, new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero)));

  [Fact]
  public async Task GetSheetTextAsync_AnswerWithBarcodes_ParsesTypeAndValue()
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler("""
      {"sheetId":"66666666-6666-6666-6666-666666666666","text":"x","source":"ocr","barcodes":[{"type":"qr","value":"https://example.com/1","corners":{"topLeft":{"x":0,"y":0}}}]}
      """));

    SheetText result = await client.GetSheetTextAsync(SheetGuid, TestContext.Current.CancellationToken);

    Assert.Equal([new SheetBarcode("qr", "https://example.com/1")], result.Barcodes);
  }

  [Theory]
  [InlineData("""null""")]
  [InlineData("""[null]""")]
  [InlineData("""[{"type":"qr"}]""")]
  public async Task GetSheetTextAsync_InvalidBarcodes_ThrowsScriniumApiException(string barcodes)
  {
    ScriniumApiClient client = CreateClient(new RecordingHttpMessageHandler(
      """{"sheetId":"66666666-6666-6666-6666-666666666666","text":"x","source":"ocr","barcodes":BARCODES}""".Replace("BARCODES", barcodes, StringComparison.Ordinal)));

    await Assert.ThrowsAsync<ScriniumApiException>(() => client.GetSheetTextAsync(SheetGuid, TestContext.Current.CancellationToken));
  }
}