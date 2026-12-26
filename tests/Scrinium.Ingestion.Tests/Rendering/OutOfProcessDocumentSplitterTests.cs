using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Ingestion.Tests.Rendering;

public class OutOfProcessDocumentSplitterTests
{
  private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

  private readonly FakeTimeProvider _time = new();

  [Fact]
  public async Task RenderAsync_RealRender_ReturnsEveryPageWithReadableFiles()
  {
    ScriptedRenderRunner runner = new();

    using (RenderedPages rendered = await RenderAsync(runner, TestFiles.Pdf(3), RenderRequest.AtUpload))
    {
      Assert.Equal(3, rendered.PageCount);
      Assert.Equal([0, 1, 2], rendered.Pages.Select(p => p.SourceIndex));
      PageRenditions first = rendered.Pages[0];
      Assert.Equal(ContentTypes.Jpeg, first.ContentTypeOf(RenditionKind.Thumbnail));
      Assert.Null(first.OpenPreviewAsync);
      Assert.Equal([0xFF, 0xD8], (await ReadAsync(first.OpenThumbnailAsync))[..2]);
      Assert.Equal("%PDF"u8.ToArray(), (await ReadAsync(first.OpenPageAsync))[..4]);
    }
  }

  [Fact]
  public async Task RenderAsync_Disposed_DeletesTheWorkDirectory()
  {
    ScriptedRenderRunner runner = new();

    RenderedPages rendered = await RenderAsync(runner, TestFiles.Pdf(1), RenderRequest.AtUpload);
    string work = Path.GetDirectoryName(runner.OutputDirectories.Single())!; // The output is always inside the work directory.
    Assert.True(Directory.Exists(work));
    rendered.Dispose();

    Assert.False(Directory.Exists(work));
  }

  [Fact]
  public async Task RenderAsync_Rejected_ThrowsIngestionRejectedWithTheReasonAndDeletesTheWorkDirectory()
  {
    ScriptedRenderRunner runner = new();

    IngestionRejectedException ex = await Assert.ThrowsAsync<IngestionRejectedException>(() =>
      RenderAsync(runner, "not a document"u8.ToArray(), RenderRequest.AtUpload));

    Assert.Equal(RenderLimits.UnknownFormatMessage, ex.Message);
    Assert.False(Directory.Exists(Path.GetDirectoryName(runner.OutputDirectories.Single())));
  }

  [Theory]
  [InlineData(RenderExitCodes.Failed)]
  [InlineData(RenderExitCodes.BadArguments)]
  [InlineData(-1073741819)]
  [InlineData(137)]
  public async Task RenderAsync_OtherExitCode_ThrowsRenderFailedWithTheCodeAndError(int exitCode)
  {
    ScriptedRenderRunner runner = new((_, _, _) => Task.FromResult(new RenderProcessResult(exitCode, "PDFium crashed")));

    RenderFailedException ex = await Assert.ThrowsAsync<RenderFailedException>(() => RenderAsync(runner, TestFiles.Pdf(1), RenderRequest.AtUpload));

    Assert.Contains(exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
    Assert.Contains("PDFium crashed", ex.Message, StringComparison.Ordinal);
    Assert.False(Directory.Exists(Path.GetDirectoryName(runner.OutputDirectories.Single())));
  }

  [Fact]
  public async Task RenderAsync_Hangs_KillsAfterTheTimeoutAndThrowsRenderFailed()
  {
    ScriptedRenderRunner runner = new(async (_, _, ct) =>
    {
      await Task.Delay(Timeout.Multiply(10), _time, ct);
      return new RenderProcessResult(RenderExitCodes.Rendered, string.Empty);
    });

    Task<RenderedPages> rendering = RenderAsync(runner, TestFiles.Pdf(1), RenderRequest.AtUpload);
    while (runner.OutputDirectories.Count == 0)
    {
      await Task.Delay(10, TestContext.Current.CancellationToken);
    }

    _time.Advance(Timeout);

    RenderFailedException ex = await Assert.ThrowsAsync<RenderFailedException>(() => rendering);
    Assert.IsType<TaskCanceledException>(ex.InnerException, exactMatch: false);
  }

  [Fact]
  public async Task RenderAsync_CallerCancels_ThrowsOperationCanceled()
  {
    using (CancellationTokenSource cancel = new())
    {
      ScriptedRenderRunner runner = new(async (_, _, ct) =>
      {
        await cancel.CancelAsync();
        ct.ThrowIfCancellationRequested();
        return new RenderProcessResult(RenderExitCodes.Rendered, string.Empty);
      });

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateSplitter(runner).RenderAsync(new MemoryStream(TestFiles.Pdf(1)), "a.pdf", RenderRequest.AtUpload, cancel.Token));
    }
  }

  [Theory]
  [InlineData("../outside.jpg")]
  [InlineData("sub/0-thumbnail.jpg")]
  [InlineData("missing.jpg")]
  [InlineData("..")]
  public async Task RenderAsync_ManifestNamesAFileOutsideTheOutput_ThrowsRenderFailed(string name)
  {
    RenderManifest manifest = new(RenderManifest.Rendered, null, 1, [new RenderedPageFiles(0, name, null, null)]);
    ScriptedRenderRunner runner = ScriptedRenderRunner.Writing(manifest);

    RenderFailedException ex = await Assert.ThrowsAsync<RenderFailedException>(() => RenderAsync(runner, TestFiles.Pdf(1), RenderRequest.AtUpload));

    Assert.Contains("did not write", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RenderAsync_ManifestPagePastThePageCount_ThrowsRenderFailed()
  {
    RenderManifest manifest = new(RenderManifest.Rendered, null, 1, [new RenderedPageFiles(4, "4-thumbnail.jpg", null, null)]);
    ScriptedRenderRunner runner = ScriptedRenderRunner.Writing(manifest, RenderExitCodes.Rendered, "4-thumbnail.jpg");

    await Assert.ThrowsAsync<RenderFailedException>(() => RenderAsync(runner, TestFiles.Pdf(1), RenderRequest.AtUpload));
  }

  [Fact]
  public async Task RenderAsync_SuccessWithoutManifest_ThrowsRenderFailed()
  {
    ScriptedRenderRunner runner = new((_, _, _) => Task.FromResult(new RenderProcessResult(RenderExitCodes.Rendered, string.Empty)));

    RenderFailedException ex = await Assert.ThrowsAsync<RenderFailedException>(() => RenderAsync(runner, TestFiles.Pdf(1), RenderRequest.AtUpload));

    Assert.Contains("manifest", ex.Message, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RenderAsync_SuccessWithARejectedManifest_ThrowsRenderFailed()
  {
    ScriptedRenderRunner runner = ScriptedRenderRunner.Writing(RenderManifest.ForRejection("odd"));

    await Assert.ThrowsAsync<RenderFailedException>(() => RenderAsync(runner, TestFiles.Pdf(1), RenderRequest.AtUpload));
  }

  [Fact]
  public async Task RenderAsync_OnePreview_PassesTheRequestToTheRenderer()
  {
    ScriptedRenderRunner runner = new();

    using (RenderedPages rendered = await RenderAsync(runner, TestFiles.Pdf(3), new RenderRequest([2], [RenditionKind.Preview])))
    {
      PageRenditions page = Assert.Single(rendered.Pages);
      Assert.Equal((2, 3), (page.SourceIndex, rendered.PageCount));
      Assert.NotNull(page.OpenPreviewAsync);
      Assert.Null(page.OpenThumbnailAsync);
      Assert.Null(page.OpenPageAsync);
    }
  }

  [Fact]
  public async Task StraightenAsync_TiltedPage_ReturnsTheCopyAndDeletesTheWorkDirectory()
  {
    ScriptedRenderRunner runner = new();

    StraightenedPage? copy = await StraightenAsync(runner, TextImages.Pdf(TextImages.Page(15)));

    Assert.NotNull(copy);
    Assert.Equal(15, copy.SkewDegrees, 0.3);
    Assert.Equal("%PDF"u8.ToArray(), copy.Pdf[..4]);
    Assert.True(copy.ImageWidth > copy.PageWidth);
    Assert.False(Directory.Exists(Path.GetDirectoryName(runner.OutputDirectories.Single())));
  }

  [Fact]
  public async Task StraightenAsync_BlankPage_ReturnsNull()
  {
    Assert.Null(await StraightenAsync(new ScriptedRenderRunner(), TextImages.Pdf(TextImages.Flat(800, 1000, 255))));
  }

  [Fact]
  public async Task StraightenAsync_Rejected_ReturnsNull()
  {
    Assert.Null(await StraightenAsync(new ScriptedRenderRunner(), "not a document"u8.ToArray()));
  }

  [Fact]
  public async Task StraightenAsync_RendererCrashes_ReturnsNullAndDeletesTheWorkDirectory()
  {
    ScriptedRenderRunner runner = new((_, _, _) => Task.FromResult(new RenderProcessResult(-1073741819, "PDFium crashed")));

    Assert.Null(await StraightenAsync(runner, TestFiles.Pdf(1)));
    Assert.False(Directory.Exists(Path.GetDirectoryName(runner.OutputDirectories.Single())));
  }

  [Theory]
  [InlineData("../outside.pdf", 10)]
  [InlineData("missing.pdf", 10)]
  [InlineData("copy.pdf", 0)]
  public async Task StraightenAsync_ManifestCannotBeTrusted_ReturnsNull(string file, int imageWidth)
  {
    RenderManifest manifest = new(RenderManifest.Rendered, null, 1, [], new StraightenedPageFile(file, 5, imageWidth, 10, 10, 10));

    Assert.Null(await StraightenAsync(ScriptedRenderRunner.Writing(manifest, RenderExitCodes.Rendered, "copy.pdf"), TestFiles.Pdf(1)));
  }

  [Fact]
  public async Task StraightenAsync_CallerCancels_ThrowsOperationCanceled()
  {
    using (CancellationTokenSource cancel = new())
    {
      ScriptedRenderRunner runner = new(async (_, _, ct) =>
      {
        await cancel.CancelAsync();
        ct.ThrowIfCancellationRequested();
        return new RenderProcessResult(RenderExitCodes.Rendered, string.Empty);
      });

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateSplitter(runner).StraightenAsync(new MemoryStream(TestFiles.Pdf(1)), cancel.Token));
    }
  }

  [Fact]
  public async Task ReadAsync_PagesWithBarcodes_ReturnsThemAndDeletesTheWorkDirectory()
  {
    ScriptedRenderRunner runner = new();
    byte[] pdf = BarcodePages.Pdf(2, BarcodePages.Place(BarcodeType.Qr, "ONE", 0), BarcodePages.Place(BarcodeType.Code128, "TWO", 1));

    IReadOnlyList<FoundBarcode>? found = await ReadBarcodesAsync(runner, pdf, [0, 1]);

    Assert.NotNull(found);
    Assert.Equal([(0, BarcodeType.Qr, "ONE"), (1, BarcodeType.Code128, "TWO")], found.Select(b => (b.SourceIndex, b.Type, b.Value)));
    Assert.All(found, b => Assert.True(b.Corners.IsWithinPage()));
    Assert.False(Directory.Exists(Assert.Single(runner.OutputDirectories)));
  }

  [Fact]
  public async Task ReadAsync_NoPagesAskedFor_StartsNoProcess()
  {
    ScriptedRenderRunner runner = new();

    Assert.Equal([], await ReadBarcodesAsync(runner, TestFiles.Pdf(1), []));
    Assert.Empty(runner.OutputDirectories);
  }

  [Fact]
  public async Task ReadAsync_RendererCrashes_ReturnsNullAndDeletesTheWorkDirectory()
  {
    ScriptedRenderRunner runner = new((_, _, _) => Task.FromResult(new RenderProcessResult(-1073741819, "access violation")));

    Assert.Null(await ReadBarcodesAsync(runner, TestFiles.Pdf(1), [0]));
    Assert.False(Directory.Exists(Assert.Single(runner.OutputDirectories)));
  }

  [Fact]
  public async Task ReadAsync_Rejected_ReturnsNull()
  {
    Assert.Null(await ReadBarcodesAsync(new ScriptedRenderRunner(), "not a document"u8.ToArray(), [0]));
  }

  public static TheoryData<int, string, string, double[]> UntrustedBarcodes => new()
  {
    { 1, "Qr", "A", [0, 0, 1, 0, 1, 1, 0, 1] },
    { 0, "Unknown", "A", [0, 0, 1, 0, 1, 1, 0, 1] },
    { 0, "MaxiCode", "A", [0, 0, 1, 0, 1, 1, 0, 1] },
    { 0, "Qr", " ", [0, 0, 1, 0, 1, 1, 0, 1] },
    { 0, "Qr", "A\0", [0, 0, 1, 0, 1, 1, 0, 1] },
    { 0, "Qr", "A", [0, 0, 1] },
    { 0, "Qr", "A", [0, 0, 1.5, 0, 1, 1, 0, 1] },
  };

  [Theory]
  [MemberData(nameof(UntrustedBarcodes))]
  public async Task ReadAsync_ManifestCannotBeTrusted_ReturnsNull(int sourceIndex, string type, string value, double[] corners)
  {
    RenderManifest manifest = new(RenderManifest.Rendered, null, 2, [], Barcodes: [new RenderedBarcode(sourceIndex, type, value, corners)]);

    Assert.Null(await ReadBarcodesAsync(ScriptedRenderRunner.Writing(manifest), TestFiles.Pdf(2), [0]));
  }

  [Fact]
  public async Task ReadAsync_ManifestWithoutBarcodeList_ReturnsNull()
  {
    Assert.Null(await ReadBarcodesAsync(ScriptedRenderRunner.Writing(new RenderManifest(RenderManifest.Rendered, null, 1, [])), TestFiles.Pdf(1), [0]));
  }

  [Theory]
  [InlineData("0-thumbnail.jpg", true)]
  [InlineData("manifest.json", true)]
  [InlineData("", false)]
  [InlineData(" ", false)]
  [InlineData(null, false)]
  [InlineData(".", false)]
  [InlineData("..", false)]
  [InlineData("a/b.jpg", false)]
  [InlineData("../b.jpg", false)]
  public void IsPlainFileName_Name_AcceptsOnlyPlainNames(string? name, bool expected)
  {
    Assert.Equal(expected, OutOfProcessDocumentSplitter.IsPlainFileName(name));
  }

  private Task<RenderedPages> RenderAsync(ScriptedRenderRunner runner, byte[] file, RenderRequest request) =>
    CreateSplitter(runner).RenderAsync(new MemoryStream(file), "Synthetic.pdf", request, TestContext.Current.CancellationToken);

  private Task<StraightenedPage?> StraightenAsync(ScriptedRenderRunner runner, byte[] page) =>
    CreateSplitter(runner).StraightenAsync(new MemoryStream(page), TestContext.Current.CancellationToken);

  private Task<IReadOnlyList<FoundBarcode>?> ReadBarcodesAsync(ScriptedRenderRunner runner, byte[] file, IReadOnlyList<int> pages) =>
    CreateSplitter(runner).ReadAsync(new MemoryStream(file), pages, BarcodeTypes.Default, TestContext.Current.CancellationToken);

  private OutOfProcessDocumentSplitter CreateSplitter(IRenderProcessRunner runner) =>
    new(runner, Options.Create(new RenderProcessOptions { Timeout = Timeout }), _time, NullLogger<OutOfProcessDocumentSplitter>.Instance);

  private static async Task<byte[]> ReadAsync(Func<CancellationToken, Task<Stream>>? open)
  {
    Assert.NotNull(open);
    using (Stream stream = await open(TestContext.Current.CancellationToken))
    using (MemoryStream copy = new())
    {
      await stream.CopyToAsync(copy, TestContext.Current.CancellationToken);
      return copy.ToArray();
    }
  }
}