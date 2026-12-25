using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Polly.CircuitBreaker;
using Scrinium.Core.Ingestion;
using Scrinium.Infrastructure.Extraction.Tika;

namespace Scrinium.Infrastructure.Tests;

public sealed class TikaOcrTests : IDisposable
{
  private static readonly byte[] Page = [0x25, 0x50, 0x44, 0x46, 0x2D, 1, 2, 3];

  // The shape of Tika 4.x's answer from the OCR preset with hOCR output (docs/benchmarks/VIEW-2.md): one page div, the
  // hOCR in a nested ocr div, each word on its own line.
  private const string OnePageXml = """
    <html xmlns="http://www.w3.org/1999/xhtml">
    <head><meta name="Content-Type" content="application/pdf"/><title></title></head>
    <body><div class="page"><div class="ocr">
      <div class="ocr_page" id="page_1" title="image &quot;input&quot;; bbox 0 0 2550 3300; ppageno 0; scan_res 300 300">
       <div class="ocr_carea" id="block_1_1" title="bbox 300 400 1200 540">
        <p class="ocr_par" id="par_1_1" lang="eng" title="bbox 300 400 1200 540">
         <span class="ocr_line" id="line_1_1" title="bbox 300 400 1200 440; baseline 0 -7; x_size 38; x_descenders 6; x_ascenders 9">
          <span class="ocrx_word" id="word_1_1" title="bbox 300 400 520 433; x_wconf 96">Synthetic</span>
          <span class="ocrx_word" id="word_1_2" title="bbox 540 400 640 433; x_wconf 95">scan</span>
          <span class="ocrx_word" id="word_1_3" title="bbox 660 400 760 433; x_wconf 94">line</span>
          <span class="ocrx_word" id="word_1_4" title="bbox 780 400 880 433; x_wconf 93">one</span>
         </span>
         <span class="ocr_line" id="line_1_2" title="bbox 300 500 900 540; baseline 0 -8; x_size 40">
          <span class="ocrx_word" id="word_1_5" title="bbox 300 500 480 532; x_wconf 91">Invoice</span>
          <span class="ocrx_word" id="word_1_6" title="bbox 500 500 900 532; x_wconf 88">ZX-48213</span>
         </span>
        </p>
       </div>
      </div>
    </div>
    </div>
    </body></html>
    """;

  // A blank page: Tesseract writes the page but no lines.
  private const string EmptyPageXml = """
    <html xmlns="http://www.w3.org/1999/xhtml">
    <head><meta name="Content-Type" content="application/pdf"/></head>
    <body><div class="page"><div class="ocr"><div class="ocr_page" id="page_1" title="bbox 0 0 2550 3300"></div></div></div></body></html>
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
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));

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
  public async Task RecognizeAsync_OnePage_ReturnsItsWordsAndTheirText()
  {
    _tika.Answer(HttpStatusCode.OK, OnePageXml);
    TikaOcr ocr = CreateOcr();

    OcrPage? page;
    using (MemoryStream input = new(Page))
    {
      page = await ocr.RecognizeAsync(input, TestContext.Current.CancellationToken);
    }

    Assert.NotNull(page);
    Assert.Equal("Synthetic scan line one\nInvoice ZX-48213", page.Text);
    Assert.Equal((2550, 3300), (page.Width, page.Height));
    Assert.Equal(2, page.Lines.Count);
    Assert.Equal(new OcrWord("ZX-48213", new OcrBox(500, 500, 900, 532), 88), page.Lines[1].Words[1]);
  }

  [Fact]
  public async Task RecognizeAsync_PageWithoutText_ReturnsEmpty()
  {
    _tika.Answer(HttpStatusCode.OK, EmptyPageXml);
    TikaOcr ocr = CreateOcr();

    using (MemoryStream input = new(Page))
    {
      OcrPage? page = await ocr.RecognizeAsync(input, TestContext.Current.CancellationToken);

      Assert.NotNull(page);
      Assert.Equal(string.Empty, page.Text);
      Assert.Empty(page.Lines);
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
  public async Task RecognizeAsync_HocrWithoutABox_ThrowsExtractionFailed()
  {
    _tika.Answer(HttpStatusCode.OK, """
      <html xmlns="http://www.w3.org/1999/xhtml"><body><div class="page"><div class="ocr">
      <div class="ocr_page" title="bbox 0 0 100 100"><span class="ocr_line" title="baseline 0 0"><span class="ocrx_word" title="x_wconf 90">word</span></span></div>
      </div></div></body></html>
      """);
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
  public async Task RecognizeAsync_BusyThenOk_SendsTheSameBodyAgainAndReturnsThePage()
  {
    _tika.Next(HttpStatusCode.TooManyRequests, retryAfter: "3");
    _tika.Answer(HttpStatusCode.OK, OnePageXml);
    using (MemoryStream input = new([9, 9, .. Page]))
    {
      // Sent from where the caller left the stream, both times.
      input.Position = 2;
      Task<OcrPage?> call = CreateOcr().RecognizeAsync(input, TestContext.Current.CancellationToken);
      Assert.False(call.IsCompleted, "It waits before it asks again.");

      _time.Advance(TimeSpan.FromSeconds(3));

      Assert.NotNull(await call);
    }

    Assert.Equal([Page, Page], _tika.Requests.Select(r => r.Body));
    Assert.All(_tika.Requests, r => Assert.True(r.RetryDisabled, "The resilience handler must not add retries of its own."));
  }

  [Fact]
  public async Task RecognizeAsync_BusyUntilTheLimit_ThrowsExtractorBusy()
  {
    _tika.Answer(HttpStatusCode.TooManyRequests, string.Empty);
    using (MemoryStream input = new(Page))
    {
      Task<OcrPage?> call = CreateOcr().RecognizeAsync(input, TestContext.Current.CancellationToken);
      for (int second = 0; second < 45; second++)
      {
        Assert.False(call.IsCompleted, $"It gave up after {second} s.");
        _time.Advance(TimeSpan.FromSeconds(1));
      }

      await Assert.ThrowsAsync<ExtractorBusyException>(() => call);
    }

    // At 0 s, then once a second up to 45 s.
    Assert.Equal(46, _tika.Requests.Count);
  }

  [Fact]
  public async Task RecognizeAsync_CircuitOpen_ThrowsHttpRequestExceptionWithTheCause()
  {
    BrokenCircuitException open = new("open");
    _tika.Fail(open);
    using (MemoryStream input = new(Page))
    {
      HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => CreateOcr().RecognizeAsync(input, TestContext.Current.CancellationToken));

      Assert.Same(open, ex.InnerException);
      Assert.Null(ex.StatusCode);
    }
  }

  [Theory]
  [InlineData("7", 7)]
  [InlineData("Fri, 25 Dec 2026 12:00:05 GMT", 5)] // As a date.
  [InlineData(null, 1)]
  [InlineData("soon", 1)]
  [InlineData("0", 1)]
  [InlineData("Fri, 25 Dec 2026 11:59:00 GMT", 1)] // Already over.
  [InlineData("600", 15)] // Never longer than 15 s at once.
  public async Task RecognizeAsync_Busy_WaitsAsRetryAfterSays(string? retryAfter, int expectedSeconds)
  {
    _tika.Next(HttpStatusCode.TooManyRequests, retryAfter: retryAfter);
    _tika.Answer(HttpStatusCode.OK, OnePageXml);
    using (MemoryStream input = new(Page))
    {
      Task<OcrPage?> call = CreateOcr().RecognizeAsync(input, TestContext.Current.CancellationToken);

      _time.Advance(TimeSpan.FromSeconds(expectedSeconds) - TimeSpan.FromMilliseconds(1));
      Assert.Single(_tika.Requests);
      _time.Advance(TimeSpan.FromMilliseconds(1));

      Assert.NotNull(await call);
      Assert.Equal(2, _tika.Requests.Count);
    }
  }

  [Fact]
  public async Task RecognizeAsync_CancelledWhileBusy_Stops()
  {
    _tika.Answer(HttpStatusCode.TooManyRequests, string.Empty);
    using (CancellationTokenSource stop = new())
    using (MemoryStream input = new(Page))
    {
      Task<OcrPage?> call = CreateOcr().RecognizeAsync(input, stop.Token);
      await stop.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    Assert.Single(_tika.Requests);
  }

  [Fact]
  public async Task RecognizeAsync_StreamThatCannotSeek_ThrowsArgument()
  {
    using (MemoryStream compressed = new())
    using (System.IO.Compression.DeflateStream input = new(compressed, System.IO.Compression.CompressionMode.Decompress))
    {
      await Assert.ThrowsAsync<ArgumentException>(() => CreateOcr().RecognizeAsync(input, TestContext.Current.CancellationToken));
    }

    Assert.Empty(_tika.Requests);
  }

  [Fact]
  public void Constructor_NullArguments_Throw()
  {
    using (HttpClient client = _tika.CreateClient())
    {
      Assert.Throws<ArgumentNullException>(() => new TikaOcr(null!, _time, NullLogger<TikaOcr>.Instance)); // Null is the case under test.
      Assert.Throws<ArgumentNullException>(() => new TikaOcr(client, null!, NullLogger<TikaOcr>.Instance)); // Null is the case under test.
      Assert.Throws<ArgumentNullException>(() => new TikaOcr(client, _time, null!)); // Null is the case under test.
    }
  }

  private TikaOcr CreateOcr() => new(_tika.CreateClient(), _time, NullLogger<TikaOcr>.Instance);
}