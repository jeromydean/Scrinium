using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// The <see cref="IngestionStage.Attach"/> stage: once the file is ready, appends one sheet per page to
/// the bundle (pointing at the file the pages come from: a PDF conversion for an original that needs one) and writes one <c>SheetIndexed</c> event per sheet, in one transaction that holds the
/// bundle's lock (so concurrent appends take turns). A job whose file another job is still processing
/// waits without counting an attempt.
/// </summary>
public sealed class AttachStage
{
  private readonly ScriniumDbContext _dbContext;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IBundleRepository _bundles;
  private readonly ISheetRepository _sheets;
  private readonly IOutboxRepository _outbox;
  private readonly IIngestionJobRepository _jobs;
  private readonly IIdGenerator _idGenerator;
  private readonly IRequestOrigin _origin;
  private readonly TimeProvider _timeProvider;
  private readonly ProcessingOptions _options;

  /// <summary>Creates the stage.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public AttachStage(
    ScriniumDbContext dbContext,
    ISourceFileRepository sourceFiles,
    IBundleRepository bundles,
    ISheetRepository sheets,
    IOutboxRepository outbox,
    IIngestionJobRepository jobs,
    IIdGenerator idGenerator,
    IRequestOrigin origin,
    TimeProvider timeProvider,
    IOptions<ProcessingOptions> options)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(bundles);
    ArgumentNullException.ThrowIfNull(sheets);
    ArgumentNullException.ThrowIfNull(outbox);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(origin);
    ArgumentNullException.ThrowIfNull(timeProvider);
    ArgumentNullException.ThrowIfNull(options);
    _dbContext = dbContext;
    _sourceFiles = sourceFiles;
    _bundles = bundles;
    _sheets = sheets;
    _outbox = outbox;
    _jobs = jobs;
    _idGenerator = idGenerator;
    _origin = origin;
    _timeProvider = timeProvider;
    _options = options.Value;
  }

  /// <summary>Runs the stage for a job this worker holds.</summary>
  /// <exception cref="IngestionRejectedException">The file failed, has no pages, or the bundle no longer exists.</exception>
  public async Task<StageOutcome> RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SourceFile file = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct)
      ?? throw new IngestionRejectedException("The uploaded file no longer exists.");

    switch (file.Status)
    {
      case SourceFileStatus.Pending when !job.OwnsSourceFile:
        // Another upload of the same file is still processing it: look again shortly.
        DateTime due = _timeProvider.GetUtcNow().UtcDateTime + IngestionRetry.WaitForSourceFile;
        return await _jobs.DeferAsync(job.Id, worker, due, ct) ? StageOutcome.Deferred : StageOutcome.LeaseLost;
      case SourceFileStatus.Pending:
        throw new InvalidOperationException($"Source file {file.Id} is still pending after its own job processed it.");
      case SourceFileStatus.Failed:
        throw new IngestionRejectedException("The file could not be processed.");
    }

    SourceFile pagesFile = await PagesFile.GetAsync(_sourceFiles, file, ct);
    if (pagesFile.Status != SourceFileStatus.Ready)
    {
      throw new InvalidOperationException($"Conversion {pagesFile.Id} is {pagesFile.Status} while its original {file.Id} is ready.");
    }

    int pageCount = pagesFile.PageCount ?? throw new IngestionRejectedException("The file has no pages.");

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      Bundle bundle = await _bundles.GetByIdAsync(job.BundleId, ct)
        ?? throw new IngestionRejectedException("The document this upload was added to no longer exists.");

      // Another upload or move into this bundle waits here until this transaction ends.
      await _bundles.LockAsync(bundle.Id, ct);
      long position = await _bundles.GetNextPositionAsync(bundle.Id, ct);
      bool appends = await _sheets.CountInBundleAsync(bundle.Id, ct) > 0;

      List<Sheet> sheets = new(pageCount);
      List<OutboxMessage> messages = new(pageCount);
      Actor actor = await _origin.GetActorAsync(ct);
      DateTimeOffset attachedAt = _timeProvider.GetUtcNow();
      for (int sourceIndex = 0; sourceIndex < pageCount; sourceIndex++)
      {
        Sheet sheet = Sheet.Create(_idGenerator.NewId(), bundle.Id, position, pagesFile.Id, sourceIndex, job.UploadedAt, job.UploadedBy);
        sheets.Add(sheet);

        // The event is queued at the upload's own instant, like the sheet it describes; the processing
        // worker attached it now, as its own system actor.
        messages.Add(new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.SheetIndexed, OutboxPayload.ForSheet(sheet.Id, bundle.Id), job.UploadedAt.UtcDateTime, actor, attachedAt));
        position = SheetPositions.After(position);
      }

      // An upload added to a document that already has pages changes its page count, so the existing
      // sheets are re-indexed too (UI-30). A new or empty bundle's sheets all come from the events above.
      if (appends)
      {
        messages.Add(new OutboxMessage(_idGenerator.NewId(), OutboxMessageTypes.BundleIndexed, OutboxPayload.ForEntity(bundle.Id), job.UploadedAt.UtcDateTime, actor, attachedAt));
      }

      // A new bundle's first sheet becomes its anchor (POC-6); appends keep the existing one. Under the lock, so two
      // first uploads can't both set it. The anchor's SheetIndexed event above indexes it with the flag.
      bundle.AnchorOn(sheets[0].Id);

      await _sheets.AddRangeAsync(sheets, ct);
      await _outbox.AddRangeAsync(messages, ct);

      bundle.Touch(_timeProvider.GetUtcNow());
      await _bundles.UpdateAsync(bundle, ct);

      string detail = string.Create(CultureInfo.InvariantCulture, $"{pageCount} {(pageCount == 1 ? "sheet" : "sheets")} in document {bundle.DocumentNumber}");
      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStage.Attach, detail, _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }
}