using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Extraction.Tika;

namespace Scrinium.Infrastructure.Tests;

public sealed class TikaExtractorTests : IDisposable
{
  private const string DocxType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
  private const string UploaderFileName = "secret-uploader-name.docx";

  private static readonly byte[] File = [0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4];

  // The shape of Tika's XML answer (docs/benchmarks/ING-5.md): an XML 1.1 declaration, a page per div, an annotation
  // inside a page, and after the pages the form fields and an attachment that brings its own page div.
  private const string ThreePagesXml = """
    <?xml version="1.1" encoding="UTF-8"?><html xmlns="http://www.w3.org/1999/xhtml">
    <head><title>&#0;</title></head>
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

  public void Dispose() => _tika.Dispose();

  [Fact]
  public async Task ExtractAsync_SendsAPutToMetaWithTheTypeAndNoFileNameOrOcr()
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
    Assert.Equal("true", request.Headers[TikaExtractor.SkipOcrHeader]);
    Assert.Equal("true", request.Headers[TikaExtractor.SkipEmbeddedHeader]);
    Assert.Equal(DocxType, request.ContentType);
    Assert.Equal(File, request.Body);
    AssertNoFileName(request);
    Assert.True(request.RetryDisabled, "Each request is sent once; the stage retries.");
  }

  [Fact]
  public async Task ExtractAsync_StringAndArrayValues_GiveOnePairPerValueThroughTheMapper()
  {
    _tika.Answer(HttpStatusCode.OK, """
      {"dc:title":"Synthetic Title","dc:creator":["First Author","Second Author"],"X-TIKA:Parsed-By":["a","b"],"pdf:PDFVersion":"1.7","xmpTPg:NPages":3,"pdf:encrypted":false,"nothing":null}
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
        new("pdf.PDFVersion", "1.7"),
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
  public async Task ExtractPageTextsAsync_SendsAPutToTikaAskingForXmlAsAPdfWithoutOcr()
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
    Assert.Equal("text/xml", request.Headers["Accept"]);
    Assert.Equal("true", request.Headers[TikaExtractor.SkipOcrHeader]);
    Assert.Equal("true", request.Headers[TikaExtractor.SkipEmbeddedHeader]);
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
  public void Constructor_NullArguments_Throw()
  {
    using (HttpClient client = _tika.CreateClient())
    {
      Assert.Throws<ArgumentNullException>(() => new TikaExtractor(null!, NullLogger<TikaExtractor>.Instance)); // Null is the case under test.
      Assert.Throws<ArgumentNullException>(() => new TikaExtractor(client, null!)); // Null is the case under test.
    }
  }

  private static void AssertNoFileName(FakeTika.Request request)
  {
    Assert.Null(request.ContentDisposition);
    Assert.DoesNotContain(request.Headers, h => h.Value.Contains("secret-uploader-name", StringComparison.Ordinal));
    Assert.DoesNotContain("secret-uploader-name", request.Uri.ToString(), StringComparison.Ordinal);
    Assert.DoesNotContain("secret-uploader-name", Encoding.Latin1.GetString(request.Body), StringComparison.Ordinal);
  }

  private TikaExtractor CreateExtractor() => new(_tika.CreateClient(), NullLogger<TikaExtractor>.Instance);
}