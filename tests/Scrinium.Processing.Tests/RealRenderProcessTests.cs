using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Ingestion;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Processing.Tests;

// Runs the real processing worker executable (copied next to the tests) as the render child process,
// as the processing worker does in production.
public sealed class RealRenderProcessTests : IDisposable
{
  private readonly DirectoryInfo _work = Directory.CreateTempSubdirectory("scrinium-real-render-");

  private static RenderCommandLine CommandLine =>
    new(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Scrinium.Processing.exe" : "Scrinium.Processing"), []);

  [Fact]
  public async Task RenderAsync_SyntheticPdf_RendersEveryPageInTheChildProcess()
  {
    byte[] pdf = SyntheticPdf.CreateDocument([["Synthetic page one"], ["Synthetic page two"], ["Synthetic page three"]]);

    using (RenderedPages rendered = await CreateSplitter().RenderAsync(new MemoryStream(pdf), "Synthetic.pdf", RenderRequest.AtUpload, TestContext.Current.CancellationToken))
    {
      Assert.Equal(3, rendered.PageCount);
      Assert.Equal([0, 1, 2], rendered.Pages.Select(p => p.SourceIndex));
      Assert.All(rendered.Pages, p => Assert.NotNull(p.OpenThumbnailAsync));
      Assert.All(rendered.Pages, p => Assert.NotNull(p.OpenPageAsync));
      Assert.All(rendered.Pages, p => Assert.Null(p.OpenPreviewAsync));
    }
  }

  [Fact]
  public async Task RenderAsync_NotADocument_IsRejectedByTheChildProcess()
  {
    IngestionRejectedException ex = await Assert.ThrowsAsync<IngestionRejectedException>(() =>
      CreateSplitter().RenderAsync(new MemoryStream("just text"u8.ToArray()), "notes.pdf", RenderRequest.AtUpload, TestContext.Current.CancellationToken));

    Assert.Equal(RenderLimits.UnknownFormatMessage, ex.Message);
  }

  [Fact]
  public async Task StraightenAsync_SyntheticPdf_MakesTheCopyInTheChildProcess()
  {
    byte[] pdf = SyntheticPdf.CreateDocument([["Synthetic page one", "with a second line of text", "and a third line of text"]]);

    StraightenedPage? copy = await CreateSplitter().StraightenAsync(new MemoryStream(pdf), TestContext.Current.CancellationToken);

    Assert.NotNull(copy);
    Assert.Equal(0, copy.SkewDegrees, 0.3);
    Assert.Equal("%PDF"u8.ToArray(), copy.Pdf[..4]);
  }

  [Fact]
  public async Task ReadAsync_SyntheticPdf_ReadsItsBarcodeInTheChildProcess()
  {
    SyntheticPdfBarcode barcode = new(1, SyntheticBarcode.Create(BarcodeType.Code128, "INV-2736"), 80, 200, 1.2);
    byte[] pdf = SyntheticPdf.CreateTextDocument([["Synthetic page one"], ["Synthetic page two"]], null, [barcode]);

    IReadOnlyList<FoundBarcode>? found = await CreateSplitter().ReadAsync(new MemoryStream(pdf), [0, 1], BarcodeTypes.Default, TestContext.Current.CancellationToken);

    Assert.NotNull(found);
    Assert.Equal((1, BarcodeType.Code128, "INV-2736"), (Assert.Single(found).SourceIndex, found[0].Type, found[0].Value));
  }

  [Fact]
  public async Task RunAsync_MissingOutputDirectory_ExitsWithBadArgumentsAndAnError()
  {
    string request = Path.Combine(_work.FullName, "request.json");
    await File.WriteAllTextAsync(request, "{}", TestContext.Current.CancellationToken);

    RenderProcessResult result = await new ProcessRenderRunner(CommandLine).RunAsync(request, Path.Combine(_work.FullName, "missing"), TestContext.Current.CancellationToken);

    Assert.Equal(RenderExitCodes.BadArguments, result.ExitCode);
    Assert.Contains("render:", result.StandardError, StringComparison.Ordinal);
  }

  [Fact]
  public async Task RunAsync_AlreadyCancelled_ThrowsOperationCanceled()
  {
    string request = Path.Combine(_work.FullName, "request.json");
    await File.WriteAllTextAsync(request, "{}", TestContext.Current.CancellationToken);

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
      new ProcessRenderRunner(CommandLine).RunAsync(request, _work.FullName, new CancellationToken(canceled: true)));
  }

  [Fact]
  public void Constructor_NullCommandLine_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new ProcessRenderRunner(null!)); // null! tests the guard.
  }

  public void Dispose() => _work.Delete(recursive: true);

  private static OutOfProcessDocumentSplitter CreateSplitter() =>
    new(
      new ProcessRenderRunner(CommandLine),
      Options.Create(new RenderProcessOptions()),
      new FakeTimeProvider(),
      NullLogger<OutOfProcessDocumentSplitter>.Instance);
}