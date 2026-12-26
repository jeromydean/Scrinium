using System.Text;
using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Services.Processing;

namespace Scrinium.Ingestion.Tests;

// ING-8: the Barcodes stage in the pipeline, with a fake reader.
public sealed class BarcodeStageTests : IDisposable
{
  private static readonly byte[] DocxBytes = Encoding.ASCII.GetBytes("PK\u0003\u0004 synthetic docx");

  private readonly IngestionHarness _harness = new();

  private Scrinium.Infrastructure.Persistence.ScriniumDbContext Db => _harness.Db;

  [Theory]
  [InlineData("a.pdf", ContentTypes.Pdf)]
  [InlineData("scan.tif", ContentTypes.Tiff)]
  public async Task ProcessNextAsync_FileWithBarcodes_StoresThemByPageInOrder(string fileName, string contentType)
  {
    _harness.Barcodes.Add(0, "FIRST");
    _harness.Barcodes.Add(0, "SECOND", BarcodeType.Qr);
    _harness.Barcodes.Add(1, "THIRD");
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 barcodes");
    IngestionAccepted accepted = await _harness.UploadAsync(fileName, content: content, contentType: contentType);

    await _harness.ProcessAllAsync();

    Assert.Equal(
      [(0, 0, BarcodeType.Code128, "FIRST"), (0, 1, BarcodeType.Qr, "SECOND"), (1, 0, BarcodeType.Code128, "THIRD")],
      (await StoredAsync()).Select(b => (b.SourceIndex, b.Ordinal, b.Type, b.Value)));
    Assert.All(await StoredAsync(), b => Assert.Equal(FakePageBarcodeReader.Corners, b.Corners));
    Assert.Equal([0, 1], Assert.Single(_harness.Barcodes.Calls));
    Assert.Equal(content, _harness.Barcodes.Source);
    Assert.Equal("Found 3 barcodes on 2 pages", await DetailAsync(accepted));
  }

  [Fact]
  public async Task ProcessNextAsync_OfficeFile_ReadsAndStoresThemOnItsConversion()
  {
    _harness.Barcodes.Add(1, "IN-THE-CONVERSION");
    await _harness.UploadAsync("Report.docx", content: DocxBytes, contentType: ContentTypes.Docx);

    await _harness.ProcessAllAsync();

    SourceFile conversion = await Db.SourceFiles.AsNoTracking().SingleAsync(f => f.ConvertedFromId != null, TestContext.Current.CancellationToken);
    Assert.Equal((conversion.Id, 1), (Assert.Single(await StoredAsync()).SourceFileId, Assert.Single(await StoredAsync()).SourceIndex));
    Assert.NotEqual(DocxBytes, _harness.Barcodes.Source);
  }

  [Fact]
  public async Task ProcessNextAsync_NoBarcodes_SaysSo()
  {
    IngestionAccepted accepted = await _harness.UploadAsync("a.pdf");

    await _harness.ProcessAllAsync();

    Assert.Empty(await StoredAsync());
    Assert.Equal("No barcodes found", await DetailAsync(accepted));
  }

  [Fact]
  public async Task ProcessNextAsync_LongFile_ReadsTwentyPagesAtATimeAndReportsProgress()
  {
    _harness.Splitter.Pages = 45;
    _harness.PageTexts.PageCount = 45;
    List<(int? Done, int? Total)> progress = [];
    _harness.Barcodes.BeforeEach = async () =>
    {
      IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
      progress.Add((job.ProgressDone, job.ProgressTotal));
    };
    await _harness.UploadAsync("long.pdf");

    await _harness.ProcessAllAsync();

    Assert.Equal([20, 20, 5], _harness.Barcodes.Calls.Select(c => c.Count));
    Assert.Equal(Enumerable.Range(0, 45), _harness.Barcodes.Calls.SelectMany(c => c));
    Assert.Equal([(null, null), (20, 45), (40, 45)], progress);
  }

  [Fact]
  public async Task ProcessNextAsync_OnePageCrashesTheReader_KeepsTheOtherPagesBarcodes()
  {
    _harness.Barcodes.Add(0, "GOOD");
    _harness.Barcodes.Add(1, "LOST");
    _harness.Barcodes.FailingPages.Add(1);
    IngestionAccepted accepted = await _harness.UploadAsync("a.pdf");

    await _harness.ProcessAllAsync();

    Assert.Equal("GOOD", Assert.Single(await StoredAsync()).Value);
    Assert.Equal<IReadOnlyList<int>>([[0, 1], [0], [1]], _harness.Barcodes.Calls);
    Assert.Equal("Found 1 barcode on 1 page; 1 page could not be read", await DetailAsync(accepted));
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Fact]
  public async Task ProcessNextAsync_OnePageFileThatCrashesTheReader_IsNotReadTwice()
  {
    _harness.Splitter.Pages = 1;
    _harness.PageTexts.PageCount = 1;
    _harness.Barcodes.FailingPages.Add(0);
    IngestionAccepted accepted = await _harness.UploadAsync("a.pdf");

    await _harness.ProcessAllAsync();

    Assert.Single(_harness.Barcodes.Calls);
    Assert.Equal("No barcodes found; 1 page could not be read", await DetailAsync(accepted));
  }

  [Fact]
  public async Task ProcessNextAsync_LeaseLostWhileReading_StoresNothing()
  {
    _harness.Barcodes.Add(0, "FIRST");
    _harness.Barcodes.BeforeEach = async () =>
      await Db.IngestionJobs.ExecuteUpdateAsync(s => s.SetProperty(j => j.LockedBy, "another-worker"), TestContext.Current.CancellationToken);
    await _harness.UploadAsync("a.pdf");

    await _harness.ProcessAllAsync();

    Assert.Empty(await StoredAsync());
    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Barcodes, "another-worker"), (job.Stage, job.LockedBy));
  }

  [Fact]
  public async Task ProcessNextAsync_SameContentAgain_ReadsNothing()
  {
    _harness.Barcodes.Add(0, "ONCE");
    byte[] content = Encoding.UTF8.GetBytes("%PDF-1.4 same content");
    await _harness.UploadAsync("a.pdf", content: content);
    await _harness.ProcessAllAsync();

    await _harness.UploadAsync("b.pdf", content: content);
    await _harness.ProcessAllAsync();

    Assert.Single(_harness.Barcodes.Calls);
    Assert.Single(await StoredAsync());
  }

  [Fact]
  public async Task ProcessNextAsync_TurnedOff_AdvancesWithoutReading()
  {
    _harness.Barcodes.Add(0, "UNREAD");
    IngestionAccepted accepted = await _harness.UploadAsync("a.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(barcodeOptions: new BarcodeOptions { Enabled = false }));

    Assert.Empty(_harness.Barcodes.Calls);
    Assert.Empty(await StoredAsync());
    Assert.Equal("Reading barcodes is turned off", await DetailAsync(accepted));
  }

  [Fact]
  public async Task ProcessNextAsync_FormatsConfigured_AsksForThoseOnly()
  {
    await _harness.UploadAsync("a.pdf");

    await _harness.ProcessAllAsync(_harness.CreatePipeline(barcodeOptions: new BarcodeOptions { Formats = ["qr", "Itf", "QR"] }));

    Assert.Equal([BarcodeType.Qr, BarcodeType.Itf], _harness.Barcodes.Types);
  }

  public void Dispose() => _harness.Dispose();

  private async Task<List<PageBarcode>> StoredAsync() =>
    await Db.PageBarcodes.AsNoTracking().OrderBy(b => b.SourceIndex).ThenBy(b => b.Ordinal).ToListAsync(TestContext.Current.CancellationToken);

  private async Task<string?> DetailAsync(IngestionAccepted accepted) =>
    (await _harness.Jobs.GetEventsAsync(accepted.JobId, TestContext.Current.CancellationToken)).Single(e => e.Stage == IngestionStage.Barcodes).Detail;
}