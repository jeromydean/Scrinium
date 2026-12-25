using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Polly.CircuitBreaker;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Extraction.Tika;

namespace Scrinium.Infrastructure.Tests;

public sealed class TikaExtractorTests : IDisposable
{
  private const string DocxType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
  private const string UploaderFileName = "secret-uploader-name.docx";

  private static readonly byte[] File = [0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4];

  // The shape of Tika 4.x's XML answer (docs/benchmarks/ING-5.md): the parsed type in the head, a page per div, an
  // annotation inside a page, and after the pages the form fields and an attachment that brings its own page div.
  private const string ThreePagesXml = """
    <html xmlns="http://www.w3.org/1999/xhtml">
    <head><meta name="Content-Type" content="application/pdf"/><title></title></head>
    <body>
      <div class="page"><p/>
        <p>1
    Alpha   line one
    </p>
        <div class="annotation"><a href="https://example.test">https://example.test</a></div>
      </div>
      <div class="page"><p/></div>
      <div class="page"><p>Gamma <b>bold</b> <i>end</i></p></div>
      <div class="acroform"><ol><li>1-1: synthetic field</li></ol></div>
      <div source="attachment" class="embedded" id="inner.pdf"/>
      <div class="page"><p>attached page</p></div>
    </body></html>
    """;

  private readonly FakeTika _tika = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));

  public void Dispose() => _tika.Dispose();

  [Fact]
  public async Task ExtractAsync_SendsAPutToMetaWithTheTypeAndNoFileName()
  {
    _tika.Answer(HttpStatusCode.OK, "{}");
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await extractor.ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken);
    }

    FakeTika.Request request = Assert.Single(_tika.Requests);
    Assert.Equal(HttpMethod.Put, request.Method);
    Assert.Equal("/" + TikaExtractor.MetadataPath, request.Uri.AbsolutePath);
    Assert.Equal("application/json", request.Headers["Accept"]);
    AssertNoTikaHeaders(request);
    Assert.Equal(DocxType, request.ContentType);
    Assert.Equal(File, request.Body);
    AssertNoFileName(request);
    Assert.True(request.RetryDisabled, "Each request is sent once; the stage retries.");
  }

  [Fact]
  public async Task ExtractAsync_StringAndArrayValues_GiveOnePairPerValueThroughTheMapper()
  {
    _tika.Answer(HttpStatusCode.OK, """
      {"dc:title":"Synthetic Title","dc:creator":["First Author","Second Author"],"tk:parsed-by":["a","b"],"pdf:pdf-version":"1.7","xmpTPg:NPages":3,"pdf:encrypted":false,"nothing":null}
      """);
    TikaExtractor extractor = CreateExtractor();

    IReadOnlyList<MetadataEntry> result;
    using (MemoryStream input = new(File))
    {
      result = await extractor.ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken);
    }

    Assert.Equal(
      [
        new("title", "Synthetic Title"),
        new("author", "First Author"),
        new("author", "Second Author"),
        new("pdf.pdf-version", "1.7"),
        new("xmpTPg.NPages", "3"),
        new("pdf.encrypted", "false"),
      ],
      result);
  }

  [Fact]
  public async Task ExtractAsync_Unprocessable_ReturnsEmpty()
  {
    _tika.Answer(HttpStatusCode.UnprocessableEntity, string.Empty);
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      Assert.Empty(await extractor.ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ExtractAsync_OkWithAContainerException_ReturnsEmpty()
  {
    // Tika 4.x answers /meta for a file it can't parse (encrypted, empty) with a 200 that names the exception.
    _tika.Answer(HttpStatusCode.OK, """
      {"tk:content-type-parser-override":"application/pdf","tk:exception:container-exception":"org.apache.tika.exception.EncryptedDocumentException: Unable to process: document is encrypted\n\tat org.apache.tika.parser.pdf.PDFParser.parse(PDFParser.java:258)\n","Content-Type":"application/pdf","dc:title":"Synthetic Title"}
      """);
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      Assert.Empty(await extractor.ExtractAsync(input, UploaderFileName, ContentTypes.Pdf, TestContext.Current.CancellationToken));
    }
  }

  [Theory]
  [InlineData(HttpStatusCode.UnsupportedMediaType)]
  [InlineData(HttpStatusCode.NotFound)]
  public async Task ExtractAsync_OtherClientError_ThrowsExtractionFailed(HttpStatusCode status)
  {
    _tika.Answer(status, "refused");
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await Assert.ThrowsAsync<ExtractionFailedException>(
        () => extractor.ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken));
    }
  }

  [Theory]
  [InlineData(HttpStatusCode.InternalServerError)]
  [InlineData(HttpStatusCode.ServiceUnavailable)]
  public async Task ExtractAsync_ServerError_ThrowsHttpRequestExceptionWithTheStatus(HttpStatusCode status)
  {
    _tika.Answer(status, "boom");
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(
        () => extractor.ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken));

      Assert.Equal(status, ex.StatusCode);
    }
  }

  [Theory]
  [InlineData("[]")]
  [InlineData("not json")]
  public async Task ExtractAsync_AnswerThatIsNotAJsonObject_ThrowsExtractionFailed(string body)
  {
    _tika.Answer(HttpStatusCode.OK, body);
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await Assert.ThrowsAsync<ExtractionFailedException>(
        () => extractor.ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ExtractAsync_InvalidContentType_ThrowsArgumentException()
  {
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await Assert.ThrowsAsync<ArgumentException>(
        () => extractor.ExtractAsync(input, UploaderFileName, "not a type", TestContext.Current.CancellationToken));
    }

    Assert.Empty(_tika.Requests);
  }

  [Fact]
  public async Task ExtractAsync_LeavesTheCallersStreamOpen()
  {
    _tika.Answer(HttpStatusCode.OK, "{}");
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await extractor.ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken);

      Assert.True(input.CanRead, "The caller owns the input stream.");
    }
  }

  [Fact]
  public async Task ExtractPageTextsAsync_SendsAPutToTikaXmlAsAPdf()
  {
    _tika.Answer(HttpStatusCode.OK, ThreePagesXml);
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await extractor.ExtractPageTextsAsync(input, TestContext.Current.CancellationToken);
    }

    FakeTika.Request request = Assert.Single(_tika.Requests);
    Assert.Equal(HttpMethod.Put, request.Method);
    Assert.Equal("/" + TikaExtractor.ContentPath, request.Uri.AbsolutePath);
    Assert.Equal("/tika/xml", request.Uri.AbsolutePath);
    Assert.Equal("text/xml", request.Headers["Accept"]);
    AssertNoTikaHeaders(request);
    Assert.Equal("application/pdf", request.ContentType);
    Assert.Equal(File, request.Body);
    AssertNoFileName(request);
    Assert.True(request.RetryDisabled, "Each request is sent once; the stage retries.");
  }

  [Fact]
  public async Task ExtractPageTextsAsync_ThreePagesAndAnAttachment_ReturnsThreeTexts()
  {
    _tika.Answer(HttpStatusCode.OK, ThreePagesXml);
    TikaExtractor extractor = CreateExtractor();

    IReadOnlyList<string>? pages;
    using (MemoryStream input = new(File))
    {
      pages = await extractor.ExtractPageTextsAsync(input, TestContext.Current.CancellationToken);
    }

    Assert.NotNull(pages);
    Assert.Equal(["1\nAlpha line one", string.Empty, "Gamma bold end"], pages);
  }

  [Fact]
  public async Task ExtractPageTextsAsync_Unprocessable_ReturnsNull()
  {
    _tika.Answer(HttpStatusCode.UnprocessableEntity, string.Empty);
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      Assert.Null(await extractor.ExtractPageTextsAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ExtractPageTextsAsync_TikaParsedTheBytesAsAnotherType_ReturnsNull()
  {
    // Tika 4.x picks the parser from the bytes: JPEG bytes sent as a PDF come back as a 200 for an image.
    _tika.Answer(HttpStatusCode.OK, """
      <html xmlns="http://www.w3.org/1999/xhtml"><head><meta name="Content-Type" content="image/jpeg"/><title></title></head><body/></html>
      """);
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      Assert.Null(await extractor.ExtractPageTextsAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ExtractPageTextsAsync_UnsupportedMediaType_ThrowsExtractionFailed()
  {
    _tika.Answer(HttpStatusCode.UnsupportedMediaType, string.Empty);
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await Assert.ThrowsAsync<ExtractionFailedException>(() => extractor.ExtractPageTextsAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ExtractPageTextsAsync_ServerError_ThrowsHttpRequestException()
  {
    _tika.Answer(HttpStatusCode.InternalServerError, "boom");
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await Assert.ThrowsAsync<HttpRequestException>(() => extractor.ExtractPageTextsAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ExtractPageTextsAsync_AnswerThatIsNotXml_ThrowsExtractionFailed()
  {
    _tika.Answer(HttpStatusCode.OK, "<html><body><div class=\"page\">&ldquo;</div></body></html>");
    TikaExtractor extractor = CreateExtractor();

    using (MemoryStream input = new(File))
    {
      await Assert.ThrowsAsync<ExtractionFailedException>(() => extractor.ExtractPageTextsAsync(input, TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ExtractPageTextsAsync_BusyThenOk_SendsTheSameBodyAgainAndReturnsTheTexts()
  {
    _tika.Next(HttpStatusCode.TooManyRequests, retryAfter: "3");
    _tika.Answer(HttpStatusCode.OK, ThreePagesXml);
    using (MemoryStream input = new([9, 9, .. File]))
    {
      // Sent from where the caller left the stream, both times.
      input.Position = 2;
      Task<IReadOnlyList<string>?> call = CreateExtractor().ExtractPageTextsAsync(input, TestContext.Current.CancellationToken);
      Assert.False(call.IsCompleted, "It waits before it asks again.");

      _time.Advance(TimeSpan.FromSeconds(3));

      Assert.NotNull(await call);
    }

    Assert.Equal([File, File], _tika.Requests.Select(r => r.Body));
    Assert.All(_tika.Requests, r => Assert.True(r.RetryDisabled, "The resilience handler must not add retries of its own."));
  }

  [Fact]
  public async Task ExtractPageTextsAsync_BusyUntilTheLimit_ThrowsExtractorBusy()
  {
    _tika.Answer(HttpStatusCode.TooManyRequests, string.Empty);
    using (MemoryStream input = new(File))
    {
      Task<IReadOnlyList<string>?> call = CreateExtractor().ExtractPageTextsAsync(input, TestContext.Current.CancellationToken);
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
  public async Task ExtractPageTextsAsync_CircuitOpen_ThrowsHttpRequestExceptionWithTheCause()
  {
    BrokenCircuitException open = new("open");
    _tika.Fail(open);
    using (MemoryStream input = new(File))
    {
      HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => CreateExtractor().ExtractPageTextsAsync(input, TestContext.Current.CancellationToken));

      Assert.Same(open, ex.InnerException);
      Assert.Null(ex.StatusCode);
    }
  }

  [Fact]
  public async Task ExtractAsync_BusyThenOk_SendsTheSameBodyAgainAndReturnsTheMetadata()
  {
    _tika.Next(HttpStatusCode.TooManyRequests, retryAfter: "3");
    _tika.Answer(HttpStatusCode.OK, "{}");
    using (MemoryStream input = new([9, 9, .. File]))
    {
      // Sent from where the caller left the stream, both times.
      input.Position = 2;
      Task<IReadOnlyList<MetadataEntry>> call = CreateExtractor().ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken);
      Assert.False(call.IsCompleted, "It waits before it asks again.");

      _time.Advance(TimeSpan.FromSeconds(3));

      Assert.NotNull(await call);
    }

    Assert.Equal([File, File], _tika.Requests.Select(r => r.Body));
    Assert.All(_tika.Requests, r => Assert.True(r.RetryDisabled, "The resilience handler must not add retries of its own."));
  }

  [Fact]
  public async Task ExtractAsync_BusyUntilTheLimit_ThrowsExtractorBusy()
  {
    _tika.Answer(HttpStatusCode.TooManyRequests, string.Empty);
    using (MemoryStream input = new(File))
    {
      Task<IReadOnlyList<MetadataEntry>> call = CreateExtractor().ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken);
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
  public async Task ExtractAsync_CircuitOpen_ThrowsHttpRequestExceptionWithTheCause()
  {
    BrokenCircuitException open = new("open");
    _tika.Fail(open);
    using (MemoryStream input = new(File))
    {
      HttpRequestException ex = await Assert.ThrowsAsync<HttpRequestException>(() => CreateExtractor().ExtractAsync(input, UploaderFileName, DocxType, TestContext.Current.CancellationToken));

      Assert.Same(open, ex.InnerException);
      Assert.Null(ex.StatusCode);
    }
  }

  [Fact]
  public void Constructor_NullArguments_Throw()
  {
    using (HttpClient client = _tika.CreateClient())
    {
      Assert.Throws<ArgumentNullException>(() => new TikaExtractor(null!, _time, NullLogger<TikaExtractor>.Instance)); // Null is the case under test.
      Assert.Throws<ArgumentNullException>(() => new TikaExtractor(client, null!, NullLogger<TikaExtractor>.Instance)); // Null is the case under test.
      Assert.Throws<ArgumentNullException>(() => new TikaExtractor(client, _time, null!)); // Null is the case under test.
    }
  }

  // OCR and attachments are switched off in the server config; Tika 4.x ignores the old X-Tika-* headers.
  private static void AssertNoTikaHeaders(FakeTika.Request request) =>
    Assert.DoesNotContain(request.Headers, h => h.Key.StartsWith("X-Tika", StringComparison.OrdinalIgnoreCase));

  private static void AssertNoFileName(FakeTika.Request request)
  {
    Assert.Null(request.ContentDisposition);
    Assert.DoesNotContain(request.Headers, h => h.Value.Contains("secret-uploader-name", StringComparison.Ordinal));
    Assert.DoesNotContain("secret-uploader-name", request.Uri.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("secret-uploader-name", Encoding.Latin1.GetString(request.Body), StringComparison.Ordinal);
  }

  private TikaExtractor CreateExtractor() => new(_tika.CreateClient(), _time, NullLogger<TikaExtractor>.Instance);
}