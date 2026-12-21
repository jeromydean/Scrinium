using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Infrastructure.Extraction.Tika;

namespace Scrinium.Infrastructure.Tests;

public sealed class TikaOcrTests : IDisposable
{
  private static readonly byte[] Page = [0x25, 0x50, 0x44, 0x46, 0x2D, 1, 2, 3];

  // The shape of Tika 4.x's answer from the OCR preset (docs/benchmarks/ING-3.md): one page div, the text in a nested
  // ocr div.
  private const string OnePageXml = """
    <html xmlns="http://www.w3.org/1999/xhtml">
    <head><meta name="Content-Type" content="application/pdf"/><title></title></head>
    <body><div class="page"><div class="ocr">Synthetic   scan line one

    Invoice ZX-48213
    </div>

    </div>
    </body></html>
    """;

  private const string EmptyPageXml = """
    <html xmlns="http://www.w3.org/1999/xhtml">
    <head><meta name="Content-Type" content="application/pdf"/></head>
    <body><div class="page"><div class="ocr"></div></div></body></html>
    """;

  private const string TwoPagesXml = """
    <html xmlns="http://www.w3.org/1999/xhtml">
    <head><meta name="Content-Type" content="application/pdf"/></head>
    <body><div class="page"><div class="ocr">one</div></div><div class="page"><div class="ocr">two</div></div></body></html>
    """;

  private const string NoPageXml = """
    <html xmlns="http://www.w3.org/1999/xhtml">
    <head><meta name="Content-Type" content="application/pdf"/></head>
    <body><p>text outside a page</p></body></html>
    """;

  private readonly FakeTika _tika = new();

  public void Dispose() => _tika.Dispose();

  [Fact]
  public async Task RecognizeAsync_SendsAPutToTheOcrPresetAsAPdfOnce()
  {
    _tika.Answer(HttpStatusCode.OK, OnePageXml);
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      await ocr.RecognizeAsync(input, TestContext.Current.CancellationToken);
    }

    FakeTika.Request request = Assert.Single(_tika.Requests);
    Assert.Equal(HttpMethod.Put, request.Method);
    Assert.Equal("/tika/preset/ocr/xml", request.Uri.AbsolutePath);
    Assert.Equal("/" + TikaOcr.OcrPath, request.Uri.AbsolutePath);
    Assert.Equal("text/xml", request.Headers["Accept"]);
    Assert.Equal("application/pdf", request.ContentType);
    Assert.Null(request.ContentDisposition);
    Assert.Equal(Page, request.Body);
    Assert.True(request.RetryDisabled, "Each request is sent once; the stage retries.");
  }

  [Fact]
  public async Task RecognizeAsync_OnePage_ReturnsItsTidiedText()
  {
    _tika.Answer(HttpStatusCode.OK, OnePageXml);
    TikaOcr ocr = CreateOcr();

    string? text;
    using (MemoryStream input = new(Page))
    {
      text = await ocr.RecognizeAsync(input, TestContext.Current.CancellationToken);
    }

    Assert.Equal("Synthetic scan line one\nInvoice ZX-48213", text);
  }

  [Fact]
  public async Task RecognizeAsync_PageWithoutText_ReturnsEmpty()
  {
    _tika.Answer(HttpStatusCode.OK, EmptyPageXml);
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      Assert.Equal(string.Empty, await ocr.RecognizeAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Theory]
  [InlineData(TwoPagesXml)]
  [InlineData(NoPageXml)]
  public async Task RecognizeAsync_NotExactlyOnePage_ThrowsExtractionFailed(string xhtml)
  {
    _tika.Answer(HttpStatusCode.OK, xhtml);
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      await Assert.ThrowsAsync<ExtractionFailedException>(() => ocr.RecognizeAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task RecognizeAsync_AnswerThatIsNotXml_ThrowsExtractionFailed()
  {
    _tika.Answer(HttpStatusCode.OK, "<html><body><div class=\"page\">&ldquo;</div></body></html>");
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      await Assert.ThrowsAsync<ExtractionFailedException>(() => ocr.RecognizeAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task RecognizeAsync_Unprocessable_ReturnsNull()
  {
    _tika.Answer(HttpStatusCode.UnprocessableEntity, string.Empty);
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      Assert.Null(await ocr.RecognizeAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task RecognizeAsync_TikaParsedTheBytesAsAnotherType_ReturnsNull()
  {
    _tika.Answer(HttpStatusCode.OK, """
      <html xmlns="http://www.w3.org/1999/xhtml"><head><meta name="Content-Type" content="image/png"/></head><body><p>text</p></body></html>
      """);
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      Assert.Null(await ocr.RecognizeAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task RecognizeAsync_UnsupportedMediaType_ThrowsExtractionFailed()
  {
    _tika.Answer(HttpStatusCode.UnsupportedMediaType, "refused");
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      await Assert.ThrowsAsync<ExtractionFailedException>(() => ocr.RecognizeAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Theory]
  [InlineData(HttpStatusCode.NotFound)] // The preset is missing from the server config: retried, then fails visibly.
  [InlineData(HttpStatusCode.InternalServerError)]
  [InlineData(HttpStatusCode.ServiceUnavailable)] // Tika's task timeout.
  public async Task RecognizeAsync_MissingPresetOrServerError_ThrowsHttpRequestExceptionWithTheStatus(HttpStatusCode status)
  {
    _tika.Answer(status, "boom");
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => ocr.RecognizeAsync(input, TestContext.Current.CancellationToken));

      Assert.Equal(status, ex.StatusCode);
    }
  }

  [Fact]
  public async Task RecognizeAsync_LeavesTheCallersStreamOpen()
  {
    _tika.Answer(HttpStatusCode.OK, OnePageXml);
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      await ocr.RecognizeAsync(input, TestContext.Current.CancellationToken);

      Assert.True(input.CanRead, "The caller owns the input stream.");
    }
  }

  [Fact]
  public async Task RecognizeAsync_NullPage_ThrowsArgumentNull()
  {
    TikaOcr ocr = CreateOcr();

    await Assert.ThrowsAsync<ArgumentNullException>(() => ocr.RecognizeAsync(null!, TestContext.Current.CancellationToken)); // Null is the case under test.
    Assert.Empty(_tika.Requests);
  }

  [Fact]
  public void Constructor_NullArguments_Throw()
  {
    using (HttpClient client = _tika.CreateClient())
    {
      Assert.Throws<ArgumentNullException>(() => new TikaOcr(null!, NullLogger<TikaOcr>.Instance)); // Null is the case under test.
      Assert.Throws<ArgumentNullException>(() => new TikaOcr(client, null!)); // Null is the case under test.
    }
  }

  private TikaOcr CreateOcr() => new(_tika.CreateClient(), NullLogger<TikaOcr>.Instance);
}