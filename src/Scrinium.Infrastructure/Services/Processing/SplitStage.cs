using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// The <see cref="IngestionStage.Split"/> stage: finds the pages of the job's file (for an original that
/// needs conversion, of its PDF conversion: <see cref="PagesFile"/>) and stores each
/// page's thumbnail and page PDF (<see cref="RenderRequest.AtUpload"/>, under keys from
/// <see cref="RenditionKeys"/>, so a retry overwrites them), several at once (<see cref="RenditionUploadGate"/>, STOR-6). Previews are not rendered here but when
/// someone asks for one (D18, RENDER-1). Page texts are read by <see cref="ExtractStage"/> (ING-5). The page
/// count and the move to the next stage commit together.
/// </summary>
public sealed class SplitStage
{
  /// <summary>The rejection of a file without pages. No file name: it is stored as the job's error, which admins see (ADMIN-1).</summary>
  public const string NoPagesMessage = "No pages were found in the file.";

  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storage;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IIngestionJobRepository _jobs;
  private readonly IDocumentSplitter _splitter;
  private readonly RenditionUploadGate _uploadGate;
  private readonly ProcessingOptions _options;

  /// <summary>Creates the stage.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public SplitStage(
    ScriniumDbContext dbContext,
    IStorageService storage,
    ISourceFileRepository sourceFiles,
    IIngestionJobRepository jobs,
    IDocumentSplitter splitter,
    RenditionUploadGate uploadGate,
    IOptions<ProcessingOptions> options)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(splitter);
    ArgumentNullException.ThrowIfNull(uploadGate);
    ArgumentNullException.ThrowIfNull(options);
    _dbContext = dbContext;
    _storage = storage;
    _sourceFiles = sourceFiles;
    _jobs = jobs;
    _splitter = splitter;
    _uploadGate = uploadGate;
    _options = options.Value;
  }

  /// <summary>Runs the stage for a job this worker holds.</summary>
  /// <exception cref="IngestionRejectedException">The file is missing or has no pages.</exception>
  /// <exception cref="InvalidOperationException">The file needs a conversion it does not have.</exception>
  public async Task<StageOutcome> RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SourceFile original = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct)
      ?? throw new IngestionRejectedException("The uploaded file no longer exists.");
    SourceFile file = await PagesFile.GetAsync(_sourceFiles, original, ct);

    int pageCount;
    using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, file, ct))
    using (RenderedPages rendered = await _splitter.RenderAsync(content, file.FileName, RenderRequest.AtUpload, ct))
    {
      pageCount = rendered.PageCount;
      if (pageCount == 0)
      {
        throw new IngestionRejectedException(NoPagesMessage);
      }

      // No OCR text layer here: a file being split has no OCR words yet (the Ocr stage runs after Split, and a job that
      // reuses a file never splits it again). Renditions rendered later go through OcrLayeredPages (VIEW-2).
      await RenditionStore.PutAsync(_storage, _uploadGate, file.Id, rendered.Pages, RenderRequest.AtUpload.Kinds, ct);
    }

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      file.MarkSplit(pageCount);
      await _sourceFiles.UpdateAsync(file, ct);
      string detail = string.Create(CultureInfo.InvariantCulture, $"{pageCount} {(pageCount == 1 ? "page" : "pages")}");
      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStage.Split, detail, _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }
}