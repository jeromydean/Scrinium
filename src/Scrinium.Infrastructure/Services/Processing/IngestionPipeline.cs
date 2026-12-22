using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// Claims ingestion jobs and runs their stages back to back while it holds the lease, so a job normally
/// completes in one claim; stopping between stages is safe. A stage that throws is retried later with
/// backoff (<see cref="IngestionRetry"/>) until <see cref="ProcessingOptions.MaxAttempts"/>; an
/// <see cref="IngestionRejectedException"/> fails the job at once. A failed job fails its own file (and the
/// file's pending conversion), and
/// deletes the new bundle it would have filled if nothing else will.
/// </summary>
public sealed partial class IngestionPipeline
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IIngestionJobRepository _jobs;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IBundleRepository _bundles;
  private readonly ISheetRepository _sheets;
  private readonly IOutboxRepository _outbox;
  private readonly ConvertStage _convert;
  private readonly SplitStage _split;
  private readonly ExtractStage _extract;
  private readonly OcrStage _ocr;
  private readonly AttachStage _attach;
  private readonly IIdGenerator _idGenerator;
  private readonly TimeProvider _timeProvider;
  private readonly ProcessingOptions _options;
  private readonly ILogger<IngestionPipeline> _logger;

  /// <summary>Creates the pipeline.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public IngestionPipeline(
    ScriniumDbContext dbContext,
    IIngestionJobRepository jobs,
    ISourceFileRepository sourceFiles,
    IBundleRepository bundles,
    ISheetRepository sheets,
    IOutboxRepository outbox,
    ConvertStage convert,
    SplitStage split,
    ExtractStage extract,
    OcrStage ocr,
    AttachStage attach,
    IIdGenerator idGenerator,
    TimeProvider timeProvider,
    IOptions<ProcessingOptions> options,
    ILogger<IngestionPipeline> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(bundles);
    ArgumentNullException.ThrowIfNull(sheets);
    ArgumentNullException.ThrowIfNull(outbox);
    ArgumentNullException.ThrowIfNull(convert);
    ArgumentNullException.ThrowIfNull(split);
    ArgumentNullException.ThrowIfNull(extract);
    ArgumentNullException.ThrowIfNull(ocr);
    ArgumentNullException.ThrowIfNull(attach);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _dbContext = dbContext;
    _jobs = jobs;
    _sourceFiles = sourceFiles;
    _bundles = bundles;
    _sheets = sheets;
    _outbox = outbox;
    _convert = convert;
    _split = split;
    _extract = extract;
    _ocr = ocr;
    _attach = attach;
    _idGenerator = idGenerator;
    _timeProvider = timeProvider;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>Claims the next due job, if any, and runs it as far as it can go.</summary>
  /// <returns><c>true</c> when a job was claimed, so the caller should look again at once.</returns>
  public async Task<bool> ProcessNextAsync(string worker, CancellationToken ct)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    IngestionJob? job = await _jobs.ClaimAsync(worker, _options.LeaseDuration, ct);
    if (job is null)
    {
      return false;
    }

    await RunAsync(job, worker, ct);
    return true;
  }

  /// <summary>Runs the stages of a job this worker has claimed, until it is done, waits, fails or is taken over.</summary>
  public async Task RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    IngestionStage stage = job.Stage;
    int failedAttempts = job.Attempts;
    while (!IngestionStages.IsFinished(stage))
    {
      // Each stage reads fresh state: nothing tracked survives from an earlier stage or a rolled-back one.
      _dbContext.ChangeTracker.Clear();
      StageOutcome outcome;
      try
      {
        outcome = await RunStageAsync(job, stage, worker, ct);
      }
      catch (OperationCanceledException) when (ct.IsCancellationRequested)
      {
        // Shutting down: the lease runs out and a worker runs the stage again.
        throw;
      }
      catch (IngestionRejectedException ex)
      {
        await FailAsync(job, stage, worker, ex, ex.Message, ct);
        return;
      }
      catch (Exception ex)
      {
        await RetryOrFailAsync(job, stage, worker, failedAttempts + 1, ex, ct);
        return;
      }

      if (outcome == StageOutcome.LeaseLost)
      {
        LogLeaseLost(_logger, job.Id.Value, stage);
        return;
      }

      if (outcome == StageOutcome.Deferred)
      {
        return;
      }

      stage = IngestionStages.Next(stage);
      failedAttempts = 0;
    }

    LogJobDone(_logger, job.Id.Value, job.BundleId.Value);
  }

  private Task<StageOutcome> RunStageAsync(IngestionJob job, IngestionStage stage, string worker, CancellationToken ct) => stage switch
  {
    IngestionStage.Convert => _convert.RunAsync(job, worker, ct),
    IngestionStage.Split => _split.RunAsync(job, worker, ct),
    IngestionStage.Extract => _extract.RunAsync(job, worker, ct),
    IngestionStage.Ocr => _ocr.RunAsync(job, worker, ct),
    IngestionStage.Attach => _attach.RunAsync(job, worker, ct),
    _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "No stage runs a finished job."),
  };

  private async Task RetryOrFailAsync(IngestionJob job, IngestionStage stage, string worker, int failedAttempts, Exception exception, CancellationToken ct)
  {
    if (IngestionRetry.IsExhausted(failedAttempts, _options.MaxAttempts))
    {
      await FailAsync(job, stage, worker, exception, rejectionReason: null, ct);
      return;
    }

    TimeSpan delay = IngestionRetry.DelayAfter(failedAttempts);
    DateTime due = _timeProvider.GetUtcNow().UtcDateTime + delay;
    _dbContext.ChangeTracker.Clear();
    if (await _jobs.RetryLaterAsync(job.Id, worker, Describe(exception), due, ct))
    {
      LogStageRetry(_logger, exception, job.Id.Value, stage, failedAttempts, delay);
    }
  }

  private async Task FailAsync(IngestionJob job, IngestionStage stage, string worker, Exception exception, string? rejectionReason, CancellationToken ct)
  {
    _dbContext.ChangeTracker.Clear();
    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      if (!await _jobs.FailAsync(job.Id, worker, Describe(exception), rejectionReason, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        LogLeaseLost(_logger, job.Id.Value, stage);
        return;
      }

      if (job.OwnsSourceFile)
      {
        // Jobs waiting on the same file fail the next time they are claimed.
        SourceFile? file = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct);
        if (file is not null)
        {
          await FailIfPendingAsync(file, ct);
          SourceFile? pagesFile = await PagesFile.FindAsync(_sourceFiles, file, ct);
          if (pagesFile is not null && !ReferenceEquals(pagesFile, file))
          {
            await FailIfPendingAsync(pagesFile, ct);
          }
        }
      }

      await DeleteBundleLeftEmptyAsync(job, ct);
      await transaction.CommitAsync(ct);
    }

    LogJobFailed(_logger, exception, job.Id.Value, job.SourceFileId.Value, stage, Describe(exception));
  }

  private async Task FailIfPendingAsync(SourceFile file, CancellationToken ct)
  {
    if (file.Status == SourceFileStatus.Pending)
    {
      file.MarkFailed();
      await _sourceFiles.UpdateAsync(file, ct);
    }
  }

  // A new bundle whose only upload failed would stay numbered, empty and invisible: delete it, retire its
  // number and remove its bundle document. A bundle with sheets, or that another upload will fill, stays.
  private async Task DeleteBundleLeftEmptyAsync(IngestionJob job, CancellationToken ct)
  {
    Bundle? bundle = await _bundles.GetByIdAsync(job.BundleId, ct);
    if (bundle is null)
    {
      return;
    }

    await _bundles.LockAsync(bundle.Id, ct);
    if (await _sheets.CountInBundleAsync(bundle.Id, ct) > 0 || await _jobs.HasUnfinishedForBundleAsync(bundle.Id, job.Id, ct))
    {
      return;
    }

    await _bundles.DeleteAsync(bundle, ct);
    DateTime now = _timeProvider.GetUtcNow().UtcDateTime;
    await _outbox.AddAsync(new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundle.Id), now), ct);
    LogEmptyBundleDeleted(_logger, bundle.Id.Value, bundle.DocumentNumber, job.Id.Value);
  }

  private static string Describe(Exception exception) => exception.GetType().Name + ": " + exception.Message;

  [LoggerMessage(Level = LogLevel.Information, Message = "Ingestion job {JobId} is done; its sheets are in bundle {BundleId}")]
  private static partial void LogJobDone(ILogger logger, Guid jobId, Guid bundleId);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Ingestion job {JobId} failed attempt {Attempt} at stage {Stage}; trying again in {Delay}")]
  private static partial void LogStageRetry(ILogger logger, Exception exception, Guid jobId, IngestionStage stage, int attempt, TimeSpan delay);

  [LoggerMessage(Level = LogLevel.Error, Message = "Ingestion job {JobId} (source file {SourceFileId}) failed at stage {Stage}: {Error}")]
  private static partial void LogJobFailed(ILogger logger, Exception exception, Guid jobId, Guid sourceFileId, IngestionStage stage, string error);

  [LoggerMessage(Level = LogLevel.Warning, Message = "Ingestion job {JobId} was taken over by another worker during stage {Stage}; its result was dropped")]
  private static partial void LogLeaseLost(ILogger logger, Guid jobId, IngestionStage stage);

  [LoggerMessage(Level = LogLevel.Information, Message = "Deleted bundle {BundleId} (document {DocumentNumber}) left empty by failed ingestion job {JobId}")]
  private static partial void LogEmptyBundleDeleted(ILogger logger, Guid bundleId, long documentNumber, Guid jobId);
}