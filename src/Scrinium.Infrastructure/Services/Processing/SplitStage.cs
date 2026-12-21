using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// The <see cref="IngestionStage.Split"/> stage: finds the pages of the job's file and stores each
/// page's renditions (under keys from <see cref="RenditionKeys"/>, so a retry overwrites them) and text.
/// The page count, the page texts and the move to the next stage commit together.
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
  public async Task<StageOutcome> RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SourceFile file = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct)
      ?? throw new IngestionRejectedException("The uploaded file no longer exists.");

    IReadOnlyList<PageRenditions> pages;
    using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, file, ct))
    {
      pages = await _splitter.SplitDocumentAsync(content, file.FileName, ct);
    }

    if (pages.Count == 0)
    {
      throw new IngestionRejectedException($"No pages were found in {file.FileName}.");
    }

    for (int sourceIndex = 0; sourceIndex < pages.Count; sourceIndex++)
    {
      PageRenditions page = pages[sourceIndex];
      string imageType = ContentTypes.FromExtension(page.ImageExtension);
      await PutAsync(RenditionKeys.For(file.Id, sourceIndex, RenditionKind.Page), page.OpenPageAsync, ContentTypes.Pdf, ct);
      await PutAsync(RenditionKeys.For(file.Id, sourceIndex, RenditionKind.Preview), page.OpenPreviewAsync, imageType, ct);
      await PutAsync(RenditionKeys.For(file.Id, sourceIndex, RenditionKind.Thumbnail), page.OpenThumbnailAsync, imageType, ct);
    }

    // A page whose text was not extracted (null) gets no row; an empty text means "no text on the page".
    List<PageText> pageTexts = pages
      .Select((page, sourceIndex) => page.Text is null ? null : PageText.Create(file.Id, sourceIndex, page.Text))
      .OfType<PageText>()
      .ToList();

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      file.MarkSplit(pages.Count);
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

  private async Task PutAsync(string blobKey, Func<CancellationToken, Task<Stream>> openStream, string contentType, CancellationToken ct)
  {
    using (Stream stream = await openStream(ct))
    {
      await _storage.PutBlobAsync(blobKey, stream, contentType, ct);
    }
  }
}