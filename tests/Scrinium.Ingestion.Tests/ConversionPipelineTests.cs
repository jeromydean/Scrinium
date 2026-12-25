using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Conversion.Gotenberg;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;
using Scrinium.Infrastructure.Services.Processing;
using Scrinium.Ingestion.Conversion;

namespace Scrinium.Ingestion.Tests;

// The Convert stage (CONV-1b) over SQLite: an upload of a type that needs conversion becomes a PDF
// conversion, whose pages become the sheets. The converter is a fake; the API doesn't accept these types yet.
public sealed class ConversionPipelineTests : IDisposable
{
  private static readonly DateTimeOffset Now = IngestionHarness.Start;
  private static readonly byte[] DocxBytes = Encoding.ASCII.GetBytes("PK\u0003\u0004 synthetic docx");

  private readonly IngestionHarness _harness = new();

  private ScriniumDbContext Db => _harness.Db;

  [Fact]
  public async Task ProcessNextAsync_DocxUpload_EndsDoneWithSheetsOnAReadyConversionAndMetadataOnTheOriginal()
  {
    IngestionAccepted accepted = await UploadDocxAsync();

    Assert.Equal(1, await _harness.ProcessAllAsync());

    IngestionJob job = await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Done, 0), (job.Stage, job.Attempts));
    SourceFile original = await Db.SourceFiles.SingleAsync(f => f.ConvertedFromId == null, TestContext.Current.CancellationToken);
    SourceFile conversion = await Db.SourceFiles.SingleAsync(f => f.ConvertedFromId != null, TestContext.Current.CancellationToken);
    Assert.Equal((SourceFileStatus.Ready, (int?)null, ContentTypes.Docx), (original.Status, original.PageCount, original.ContentType));
    Assert.Equal((SourceFileStatus.Ready, (int?)FakeDocumentSplitter.PageCount, ContentTypes.Pdf), (conversion.Status, conversion.PageCount, conversion.ContentType));
    Assert.Equal((original.Id, "Report.docx"), (conversion.ConvertedFromId, conversion.FileName));
    List<Sheet> sheets = await Db.Sheets.ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(FakeDocumentSplitter.PageCount, sheets.Count);
    Assert.All(sheets, s => Assert.Equal((accepted.BundleId, conversion.Id), (s.BundleId, s.SourceFileId)));
    List<SourceFileMetadata> metadata = await Db.SourceFileMetadata.ToListAsync(TestContext.Current.CancellationToken);
    Assert.NotEmpty(metadata);
    Assert.All(metadata, m => Assert.Equal(original.Id, m.SourceFileId));
  }

  [Fact]
  public async Task ProcessNextAsync_DocxUpload_ConvertsTheStoredBytesWithTheCanonicalExtensionAndStoresThePdf()
  {
    await UploadDocxAsync();

    await _harness.ProcessAllAsync();

    (byte[] content, string extension) = Assert.Single(_harness.Converter.Calls);
    Assert.Equal(DocxBytes, content);
    Assert.Equal(".docx", extension);
    SourceFile conversion = await Db.SourceFiles.SingleAsync(f => f.ConvertedFromId != null, TestContext.Current.CancellationToken);
    byte[] pdf = FakeDocumentConverter.PdfFor(1);
    Assert.Equal((long)pdf.Length, conversion.SizeBytes);
    Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(pdf)), conversion.ContentHash);
    Assert.Equal(pdf, await ReadBlobAsync(conversion.BlobKey));
  }

  [Fact]
  public async Task ProcessNextAsync_DocxUpload_SplitsTheConversionAndKeysItsTextsAndRenditionsByIt()
  {
    byte[]? split = null;
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .Returns((Stream stream, string fileName, RenderRequest request, CancellationToken ct) =>
      {
        split = ReadAll(stream);
        return _harness.Splitter.RenderAsync(stream, fileName, request, ct);
      });
    await UploadDocxAsync();

    await _harness.ProcessAllAsync(_harness.CreatePipeline(splitter.Object));

    Assert.Equal(FakeDocumentConverter.PdfFor(1), split);
    Identity conversionId = (await Db.SourceFiles.SingleAsync(f => f.ConvertedFromId != null, TestContext.Current.CancellationToken)).Id;
    Assert.All(await Db.PageTexts.ToListAsync(TestContext.Current.CancellationToken), t => Assert.Equal(conversionId, t.SourceFileId));
    Assert.Contains(RenditionKeys.For(conversionId, 0, RenditionKind.Thumbnail), _harness.Storage.Keys);
  }

  [Fact]
  public async Task ProcessNextAsync_DocxUpload_ReadsThePageTextsFromTheConversionNotTheOriginal()
  {
    await UploadDocxAsync();

    await _harness.ProcessAllAsync();

    byte[] pdf = FakeDocumentConverter.PdfFor(1);
    Assert.Equal(pdf, Assert.Single(_harness.PageTexts.Calls));
    Identity conversionId = (await Db.SourceFiles.SingleAsync(f => f.ConvertedFromId != null, TestContext.Current.CancellationToken)).Id;
    List<PageText> texts = await Db.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      [(conversionId, 0, FakePageTextExtractor.TextOf(0, pdf)), (conversionId, 1, FakePageTextExtractor.TextOf(1, pdf))],
      texts.Select(t => (t.SourceFileId, t.SourceIndex, t.Text)));
  }

  [Fact]
  public async Task ProcessNextAsync_DocxConversionWithoutPageTexts_IsNotReadByOcrAndBothFilesBecomeReady()
  {
    // OCR of Office originals is out of scope (ING-3): a conversion's pages keep what the text layer gave.
    _harness.PageTexts.PageCount = 0;
    await UploadDocxAsync();

    await _harness.ProcessAllAsync();

    Assert.Empty(_harness.Ocr.Calls);
    Assert.Equal(0, await Db.PageTexts.CountAsync(TestContext.Current.CancellationToken));
    Assert.All(await Db.SourceFiles.ToListAsync(TestContext.Current.CancellationToken), f => Assert.Equal(SourceFileStatus.Ready, f.Status));
    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.SingleAsync(TestContext.Current.CancellationToken)).Stage);
  }

  [Fact]
  public async Task ProcessNextAsync_SameDocxTwice_ConvertsOnceAndAttachesBothUploadsToTheSameConversion()
  {
    IngestionAccepted first = await UploadDocxAsync();
    _harness.Time.Advance(TimeSpan.FromSeconds(1));
    IngestionAccepted second = await _harness.UploadAsync("Copy.docx", tokens: ["user_bob"], content: DocxBytes, contentType: ContentTypes.Docx);

    await _harness.ProcessAllAsync();
    _harness.Time.Advance(IngestionRetry.WaitForSourceFile);
    await _harness.ProcessAllAsync();

    Assert.Single(_harness.Converter.Calls);
    Assert.All(await Db.IngestionJobs.ToListAsync(TestContext.Current.CancellationToken), j => Assert.Equal(IngestionStage.Done, j.Stage));
    SourceFile conversion = await Db.SourceFiles.SingleAsync(f => f.ConvertedFromId != null, TestContext.Current.CancellationToken);
    Assert.Equal(2, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.Sheets.CountAsync(s => s.BundleId == first.BundleId && s.SourceFileId == conversion.Id, TestContext.Current.CancellationToken));
    Assert.Equal(FakeDocumentSplitter.PageCount, await Db.Sheets.CountAsync(s => s.BundleId == second.BundleId && s.SourceFileId == conversion.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_ConverterRejectsTheFile_FailsTheJobAndTheOriginalLeavesNoConversionAndKeepsTheBundle()
  {
    _harness.Converter.Failures.Enqueue(new IngestionRejectedException("Password-protected files are not accepted."));
    IngestionAccepted accepted = await UploadDocxAsync();

    Assert.Equal(1, await _harness.ProcessAllAsync());

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, "Password-protected files are not accepted.", 1), (job.Stage, job.RejectionReason, job.Attempts));
    SourceFile original = await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((SourceFileStatus.Failed, false), (original.Status, original.IsConversion));
    // No PDF was stored: the only blob is the original upload.
    Assert.Equal([(SourceFileKeys.For(original.Id), ContentTypes.Docx)], _harness.Storage.Puts);
    Assert.Equal([original.BlobKey], _harness.Storage.Keys);
    // API-2: a failed upload keeps its bundle, so it can be retried with the same number and access.
    Assert.True(await Db.Bundles.AnyAsync(b => b.Id == accepted.BundleId, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_ConversionFails_RetriesLaterWithAnAttemptCountedThenFinishes()
  {
    _harness.Converter.Failures.Enqueue(new ConversionFailedException("Gotenberg answered 503."));
    await UploadDocxAsync();

    await _harness.ProcessAllAsync();

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Convert, 1, (Now + IngestionRetry.FirstDelay).UtcDateTime), (job.Stage, job.Attempts, job.NotBefore));
    Assert.Contains("503", job.LastError, StringComparison.Ordinal);
    Assert.Equal(SourceFileStatus.Pending, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);

    _harness.Time.Advance(IngestionRetry.FirstDelay);
    await _harness.ProcessAllAsync();

    Assert.Equal(IngestionStage.Done, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    Assert.Equal(2, _harness.Converter.Calls.Count);
    Assert.Single(await Db.SourceFiles.Where(f => f.ConvertedFromId != null).ToListAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ConvertStage_AnotherWorkerTookTheJob_CommitsNoConversionAndDeletesTheUploadedPdf()
  {
    await UploadDocxAsync();
    IngestionJob job = await ClaimAsync();

    StageOutcome outcome = await CreateConvertStage().RunAsync(job, "another-worker", TestContext.Current.CancellationToken);

    Assert.Equal(StageOutcome.LeaseLost, outcome);
    Db.ChangeTracker.Clear();
    Assert.Equal(1, await Db.SourceFiles.CountAsync(TestContext.Current.CancellationToken));
    Assert.Equal(IngestionStage.Convert, (await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Stage);
    (string pdfKey, string pdfType) = _harness.Storage.Puts[^1];
    Assert.Equal((2, ContentTypes.Pdf), (_harness.Storage.Puts.Count, pdfType));
    Assert.Equal([pdfKey], _harness.Storage.Deletes);
    Assert.Equal([SourceFileKeys.For(job.SourceFileId)], _harness.Storage.Keys);
  }

  [Fact]
  public async Task ConvertStage_CommitFailsAfterTheUpload_DeletesTheUploadedPdfAndRethrows()
  {
    await UploadDocxAsync();
    IngestionJob job = await ClaimAsync();
    ConvertStage stage = CreateConvertStage();
    Assert.Equal(StageOutcome.Advanced, await stage.RunAsync(job, IngestionHarness.Worker, TestContext.Current.CancellationToken));
    Db.ChangeTracker.Clear();

    // A second conversion of the same original breaks the unique index at the commit.
    await Assert.ThrowsAsync<DbUpdateException>(() => stage.RunAsync(job, IngestionHarness.Worker, TestContext.Current.CancellationToken));

    // Puts: the original, the committed conversion, the failed one. Only the last is deleted.
    Assert.Equal(3, _harness.Storage.Puts.Count);
    Assert.Equal([_harness.Storage.Puts[2].Key], _harness.Storage.Deletes);
    Db.ChangeTracker.Clear();
    SourceFile conversion = await Db.SourceFiles.SingleAsync(f => f.ConvertedFromId != null, TestContext.Current.CancellationToken);
    Assert.Equal(SourceFileKeys.For(conversion.Id), conversion.BlobKey);
    Assert.Equal((SourceFileKeys.For(conversion.Id), ContentTypes.Pdf), _harness.Storage.Puts[1]);
    Assert.Contains(conversion.BlobKey, _harness.Storage.Keys);
  }

  [Fact]
  public async Task ProcessNextAsync_SplitFailsAfterConversion_FailsTheOriginalAndTheConversion()
  {
    Mock<IDocumentSplitter> splitter = new();
    splitter
      .Setup(s => s.RenderAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<RenderRequest>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new RenderedPages(0, []));
    await UploadDocxAsync();

    await _harness.ProcessAllAsync(_harness.CreatePipeline(splitter.Object));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, SplitStage.NoPagesMessage), (job.Stage, job.RejectionReason));
    List<SourceFile> files = await Db.SourceFiles.ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(2, files.Count);
    Assert.All(files, f => Assert.Equal(SourceFileStatus.Failed, f.Status));
  }

  [Fact]
  public async Task ProcessNextAsync_Preparer_ItsBytesGoToTheConverterAndTheStoredOriginalStaysUnchanged()
  {
    byte[] prepared = Encoding.UTF8.GetBytes("prepared input");
    Mock<IConversionInputPreparer> preparer = new();
    preparer.Setup(p => p.Prepare(It.IsAny<ReadOnlyMemory<byte>>(), ContentTypes.Docx)).Returns(prepared);
    await UploadDocxAsync();

    await _harness.ProcessAllAsync(_harness.CreatePipeline(preparer: preparer.Object));

    Assert.Equal(prepared, Assert.Single(_harness.Converter.Calls).Content);
    SourceFile original = await Db.SourceFiles.SingleAsync(f => f.ConvertedFromId == null, TestContext.Current.CancellationToken);
    Assert.Equal(DocxBytes, await ReadBlobAsync(original.BlobKey));
  }

  [Fact]
  public async Task ProcessNextAsync_PreparerRejectsTheFile_FailsTheJobWithoutCallingTheConverter()
  {
    Mock<IConversionInputPreparer> preparer = new();
    preparer
      .Setup(p => p.Prepare(It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<string>()))
      .Throws(new IngestionRejectedException("Macro-enabled Office files are not accepted."));
    await UploadDocxAsync();

    await _harness.ProcessAllAsync(_harness.CreatePipeline(preparer: preparer.Object));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, "Macro-enabled Office files are not accepted."), (job.Stage, job.RejectionReason));
    Assert.Empty(_harness.Converter.Calls);
  }

  [Fact]
  public async Task ProcessNextAsync_RealInspectorRejectsAMacroEnabledDocx_FailsTheJobWithoutCallingTheConverter()
  {
    byte[] macroDocx = AppendVbaProjectEntry(SyntheticOfficeFiles.Docx(["Page 1"]));
    await _harness.UploadAsync("Macro.docx", content: macroDocx, contentType: ContentTypes.Docx);

    await _harness.ProcessAllAsync(_harness.CreatePipeline(preparer: new OfficeFileInspector()));

    IngestionJob job = await Db.IngestionJobs.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal((IngestionStage.Failed, UploadValidator.MacroEnabledMessage), (job.Stage, job.RejectionReason));
    Assert.Empty(_harness.Converter.Calls);
  }

  private static byte[] AppendVbaProjectEntry(byte[] zipBytes)
  {
    using (MemoryStream stream = new())
    {
      stream.Write(zipBytes);
      stream.Position = 0;
      using (ZipArchive archive = new(stream, ZipArchiveMode.Update, leaveOpen: true))
      {
        ZipArchiveEntry entry = archive.CreateEntry("word/vbaProject.bin");
        using (Stream entryStream = entry.Open())
        {
          entryStream.Write(Encoding.UTF8.GetBytes("not really a macro"));
        }
      }

      return stream.ToArray();
    }
  }

  [Fact]
  public async Task SplitStage_FileThatNeedsAConversionItDoesNotHave_ThrowsInvalidOperationException()
  {
    await UploadDocxAsync();
    IngestionJob job = await ClaimAsync();
    SplitStage split = new(Db, _harness.Storage, new SourceFileRepository(Db), _harness.Jobs, _harness.Splitter, new RenditionUploadGate(Options.Create(new ProcessingOptions())), Options.Create(new ProcessingOptions()));

    await Assert.ThrowsAsync<InvalidOperationException>(() => split.RunAsync(job, IngestionHarness.Worker, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ProcessNextAsync_PdfUpload_NeverCallsTheConverter()
  {
    await _harness.IngestAsync("plain.pdf");

    Assert.Empty(_harness.Converter.Calls);
    Assert.Equal(SourceFileStatus.Ready, (await Db.SourceFiles.SingleAsync(TestContext.Current.CancellationToken)).Status);
  }

  public void Dispose() => _harness.Dispose();

  private Task<IngestionAccepted> UploadDocxAsync() =>
    _harness.UploadAsync("Report.docx", content: DocxBytes, contentType: ContentTypes.Docx);

  private ConvertStage CreateConvertStage() =>
    new(
      Db,
      _harness.Storage,
      new SourceFileRepository(Db),
      _harness.Jobs,
      new PassThroughConversionInputPreparer(),
      _harness.Converter,
      _harness.Ids,
      Options.Create(new ProcessingOptions()),
      NullLogger<ConvertStage>.Instance);

  private async Task<IngestionJob> ClaimAsync() =>
    await _harness.Jobs.ClaimAsync(IngestionHarness.Worker, TimeSpan.FromMinutes(10), TestContext.Current.CancellationToken)
      ?? throw new InvalidOperationException("No job to claim.");

  private async Task<byte[]> ReadBlobAsync(string blobKey)
  {
    StoredBlob blob = await _harness.Storage.OpenBlobAsync(blobKey, TestContext.Current.CancellationToken)
      ?? throw new InvalidOperationException("No blob " + blobKey + ".");
    using (Stream content = blob.Content)
    {
      return ReadAll(content);
    }
  }

  private static byte[] ReadAll(Stream stream)
  {
    using (MemoryStream copy = new())
    {
      stream.CopyTo(copy);
      return copy.ToArray();
    }
  }
}