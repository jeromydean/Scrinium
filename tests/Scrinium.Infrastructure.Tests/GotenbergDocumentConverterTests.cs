using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Conversion.Gotenberg;

namespace Scrinium.Infrastructure.Tests;

public sealed class GotenbergDocumentConverterTests : IDisposable
{
  private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nsynthetic converted document\n%%EOF");
  private static readonly byte[] Docx = [0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4];

  private readonly FakeGotenberg _gotenberg = new();

  public void Dispose() => _gotenberg.Dispose();

  [Fact]
  public async Task ConvertToPdfAsync_Docx_PostsOneFilesPartNamedDocumentDocxWithoutRetry()
  {
    _gotenberg.Answer(HttpStatusCode.OK, Pdf);
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    using (await converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken))
    {
    }

    FakeGotenberg.Request request = Assert.Single(_gotenberg.Requests);
    Assert.Equal(HttpMethod.Post, request.Method);
    Assert.Equal("/" + GotenbergDocumentConverter.ConvertPath, request.Uri.AbsolutePath);
    Assert.StartsWith("multipart/form-data", request.ContentType, StringComparison.Ordinal);
    Assert.Equal(1, Count(request.Body, "Content-Disposition"));
    Assert.Contains("name=files", request.BodyText, StringComparison.Ordinal);
    Assert.Contains("filename=document.docx", request.BodyText, StringComparison.Ordinal);
    Assert.True(Contains(request.Body, Docx), "The file's bytes are in the body.");
    Assert.True(request.RetryDisabled, "The HTTP layer must not retry a conversion.");
  }

  [Fact]
  public async Task ConvertToPdfAsync_Ok_ReturnsThePdfAndLeavesTheCallersStreamOpen()
  {
    _gotenberg.Answer(HttpStatusCode.OK, Pdf);
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      using (ConvertedDocument result = await converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken))
      {
        Assert.Equal(Pdf.Length, result.Length);
        Assert.Equal(0, result.Content.Position);
        using (MemoryStream copy = new())
        {
          await result.Content.CopyToAsync(copy, TestContext.Current.CancellationToken);
          Assert.Equal(Pdf, copy.ToArray());
        }
      }

      Assert.True(input.CanRead, "The caller owns the input stream.");
    }
  }

  [Fact]
  public async Task ConvertToPdfAsync_OkWithoutPdfSignature_ThrowsConversionFailed()
  {
    _gotenberg.Answer(HttpStatusCode.OK, Encoding.ASCII.GetBytes("<html>not a pdf</html>"));
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      await Assert.ThrowsAsync<ConversionFailedException>(() => converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ConvertToPdfAsync_OkWithEmptyBody_ThrowsConversionFailed()
  {
    _gotenberg.Answer(HttpStatusCode.OK, []);
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      await Assert.ThrowsAsync<ConversionFailedException>(() => converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ConvertToPdfAsync_ContentLengthOverTheCap_IsRejected()
  {
    _gotenberg.AnswerWithLength(ConversionLimits.MaxOutputBytes + 1);
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      IngestionRejectedException ex = await Assert.ThrowsAsync<IngestionRejectedException>(
        () => converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken));

      Assert.Equal(ConversionLimits.OutputTooLargeMessage, ex.Message);
    }
  }

  [Fact]
  public async Task ConvertToPdfAsync_StreamedBodyOverTheCap_IsRejected()
  {
    _gotenberg.AnswerWithEndlessPdf();
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      IngestionRejectedException ex = await Assert.ThrowsAsync<IngestionRejectedException>(
        () => converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken));

      Assert.Equal(ConversionLimits.OutputTooLargeMessage, ex.Message);
    }
  }

  [Fact]
  public async Task ConvertToPdfAsync_BadRequestMentioningAPassword_RejectsWithThePasswordMessage()
  {
    _gotenberg.Answer(HttpStatusCode.BadRequest, Encoding.UTF8.GetBytes("The document 'document.docx' is password-protected. Provide its password in the 'password' form field."));
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      IngestionRejectedException ex = await Assert.ThrowsAsync<IngestionRejectedException>(
        () => converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken));

      Assert.Equal(ConversionLimits.PasswordProtectedMessage, ex.Message);
    }
  }

  [Fact]
  public async Task ConvertToPdfAsync_OtherBadRequest_RejectsWithAGenericMessageWithoutGotenbergsText()
  {
    _gotenberg.Answer(HttpStatusCode.BadRequest, Encoding.UTF8.GetBytes("Invalid form data: internal detail /tmp/secret-path"));
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      IngestionRejectedException ex = await Assert.ThrowsAsync<IngestionRejectedException>(
        () => converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken));

      Assert.Equal("The file could not be converted. It may be damaged or not a DOCX file.", ex.Message);
      Assert.DoesNotContain("secret-path", ex.Message, StringComparison.Ordinal);
    }
  }

  [Theory]
  [InlineData(HttpStatusCode.ServiceUnavailable)]
  [InlineData(HttpStatusCode.InternalServerError)]
  [InlineData(HttpStatusCode.BadGateway)]
  [InlineData(HttpStatusCode.NotFound)]
  public async Task ConvertToPdfAsync_ServerFailure_ThrowsConversionFailedWithoutGotenbergsText(HttpStatusCode status)
  {
    _gotenberg.Answer(status, Encoding.UTF8.GetBytes("LibreOffice failed: /tmp/secret-path"));
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      ConversionFailedException ex = await Assert.ThrowsAsync<ConversionFailedException>(
        () => converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken));

      Assert.DoesNotContain("secret-path", ex.Message, StringComparison.Ordinal);
    }
  }

  [Fact]
  public async Task ConvertToPdfAsync_NetworkError_PropagatesForTheStageToRetry()
  {
    _gotenberg.Fail(new HttpRequestException("connection refused"));
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      await Assert.ThrowsAsync<HttpRequestException>(() => converter.ConvertToPdfAsync(input, ".docx", TestContext.Current.CancellationToken));
    }
  }

  [Fact]
  public async Task ConvertToPdfAsync_CancelledToken_IsPassedToTheRequest()
  {
    _gotenberg.Answer(HttpStatusCode.OK, Pdf);
    GotenbergDocumentConverter converter = CreateConverter();
    using (CancellationTokenSource cancelled = new())
    using (MemoryStream input = new(Docx))
    {
      await cancelled.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => converter.ConvertToPdfAsync(input, ".docx", cancelled.Token));
    }

    Assert.True(_gotenberg.LastTokenWasCancelled);
  }

  [Theory]
  [InlineData("docx")]
  [InlineData(".DOCX")]
  [InlineData("")]
  [InlineData(".")]
  [InlineData("../x")]
  [InlineData(".docx\r\nX-Injected: 1")]
  [InlineData(".verylongextension")]
  public async Task ConvertToPdfAsync_ExtensionNotFromTheTable_Throws(string extension)
  {
    GotenbergDocumentConverter converter = CreateConverter();

    using (MemoryStream input = new(Docx))
    {
      await Assert.ThrowsAsync<ArgumentException>(() => converter.ConvertToPdfAsync(input, extension, TestContext.Current.CancellationToken));
    }

    Assert.Empty(_gotenberg.Requests);
  }

  [Fact]
  public async Task ConvertToPdfAsync_NullArguments_Throw()
  {
    GotenbergDocumentConverter converter = CreateConverter();

    await Assert.ThrowsAsync<ArgumentNullException>(() => converter.ConvertToPdfAsync(null!, ".docx", TestContext.Current.CancellationToken)); // null! tests the guard.
    using (MemoryStream input = new(Docx))
    {
      await Assert.ThrowsAsync<ArgumentNullException>(() => converter.ConvertToPdfAsync(input, null!, TestContext.Current.CancellationToken)); // null! tests the guard.
    }
  }

  [Fact]
  public void Constructor_NullArguments_Throw()
  {
    using (HttpClient client = new())
    {
      Assert.Throws<ArgumentNullException>(() => new GotenbergDocumentConverter(null!, NullLogger<GotenbergDocumentConverter>.Instance)); // null! tests the guard.
      Assert.Throws<ArgumentNullException>(() => new GotenbergDocumentConverter(client, null!)); // null! tests the guard.
    }
  }

  private GotenbergDocumentConverter CreateConverter() => new(_gotenberg.CreateClient(), NullLogger<GotenbergDocumentConverter>.Instance);

  private static int Count(byte[] haystack, string needle)
  {
    string text = Encoding.Latin1.GetString(haystack);
    int count = 0;
    for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
    {
      count++;
    }

    return count;
  }

  private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;
}