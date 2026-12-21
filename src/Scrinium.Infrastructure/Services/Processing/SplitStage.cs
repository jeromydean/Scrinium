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
/// <see cref="RenditionKeys"/>, so a retry overwrites them) and text. Previews are not rendered here
/// but when someone asks for one (D18, RENDER-1). The page count, the page texts and the move to the
/// next stage commit together.
/// </summary>
public sealed class SplitStage
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storage;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IIngestionJobRepository _jobs;
  private readonly IDocumentSplitter _splitter;
  private readonly ProcessingOptions _options;

  /// <summary>Creates the stage.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public SplitStage(
    ScriniumDbContext dbContext,
    IStorageService storage,
    ISourceFileRepository sourceFiles,
    IIngestionJobRepository jobs,
    IDocumentSplitter splitter,
    IOptions<ProcessingOptions> options)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(splitter);
    ArgumentNullException.ThrowIfNull(options);
    _dbContext = dbContext;
    _storage = storage;
    _sourceFiles = sourceFiles;
    _jobs = jobs;
    _splitter = splitter;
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
    List<PageText> pageTexts;
    using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, file, ct))
    using (RenderedPages rendered = await _splitter.RenderAsync(content, file.FileName, RenderRequest.AtUpload, ct))
    {
      pageCount = rendered.PageCount;
      if (pageCount == 0)
      {
        throw new IngestionRejectedException($"No pages were found in {file.FileName}.");
      }

      await RenditionStore.PutAsync(_storage, file.Id, rendered.Pages, RenderRequest.AtUpload.Kinds, ct);

      // A page whose text was not extracted (null) gets no row; an empty text means "no text on the page".
      pageTexts = rendered.Pages
        .Where(page => page.Text is not null)
        .Select(page => PageText.Create(file.Id, page.SourceIndex, page.Text ?? string.Empty))
        .ToList();
    }

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      file.MarkSplit(pageCount);
      await _sourceFiles.UpdateAsync(file, ct);
      await _sourceFiles.ReplacePageTextsAsync(file.Id, pageTexts, ct);
      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStages.Next(IngestionStage.Split), _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }
}