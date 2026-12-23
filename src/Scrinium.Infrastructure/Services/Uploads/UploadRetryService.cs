using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Uploads;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Uploads;

/// <summary>
/// Retries a failed upload (API-2): its job starts again from the beginning (<see cref="IngestionStages.Restart"/>)
/// in one transaction. A failed file is reopened with a guarded update, so the job that reopens it processes it;
/// a job whose file is ready, or pending while another upload processes it, only attaches its sheets once the
/// file is ready. A pending file nobody else works on is taken over too. A failed job keeps its bundle, so the retry keeps the document number and access.
/// </summary>
public sealed partial class UploadRetryService : IUploadRetryService
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IIngestionJobRepository _jobs;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly ILogger<UploadRetryService> _logger;

  /// <summary>Creates the service.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public UploadRetryService(ScriniumDbContext dbContext, IIngestionJobRepository jobs, ISourceFileRepository sourceFiles, ILogger<UploadRetryService> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(logger);
    _dbContext = dbContext;
    _jobs = jobs;
    _sourceFiles = sourceFiles;
    _logger = logger;
  }

  /// <inheritdoc />
  public async Task<UploadRetryOutcome> RetryAsync(Identity jobId, IReadOnlyList<string> callerTokens, string callerSubject, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    ArgumentNullException.ThrowIfNull(callerTokens);
    ArgumentException.ThrowIfNullOrWhiteSpace(callerSubject);

    UploadListEntry? entry = await _jobs.FindVisibleAsync(jobId, callerTokens, callerSubject, ct);
    if (entry is null)
    {
      return UploadRetryOutcome.NotFound;
    }

    if (!string.Equals(entry.Job.UploadedBy, callerSubject, StringComparison.Ordinal))
    {
      return UploadRetryOutcome.Forbidden;
    }

    if (entry.Job.Stage != IngestionStage.Failed)
    {
      return UploadRetryOutcome.NotFailed;
    }

    if (entry.DocumentNumber is null)
    {
      return UploadRetryOutcome.BundleGone;
    }

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      SourceFile file = await _sourceFiles.GetByIdAsync(entry.Job.SourceFileId, ct)
        ?? throw new InvalidOperationException($"Source file {entry.Job.SourceFileId} of job {jobId} is missing.");
      // The job processes the file when it reopens it, or when the file is pending with no other upload
      // at work on it (it would otherwise wait for nobody).
      bool owns = await _sourceFiles.ReopenIfFailedAsync(file.Id, ct)
        || (file.Status == SourceFileStatus.Pending && !await _jobs.HasUnfinishedForSourceFileAsync(file.Id, jobId, ct));
      SourceFile? conversion = await _sourceFiles.FindConversionAsync(file.Id, ct);
      if (owns && conversion is not null)
      {
        await _sourceFiles.ReopenIfFailedAsync(conversion.Id, ct);
      }

      IngestionStage stage = IngestionStages.Restart(owns, file.ContentType, conversion is not null);
      if (!await _jobs.RestartAsync(jobId, owns, stage, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return UploadRetryOutcome.NotFailed;
      }

      await transaction.CommitAsync(ct);
      LogRestarted(_logger, jobId.Value, stage, owns);
      return UploadRetryOutcome.Restarted;
    }
  }

  [LoggerMessage(Level = LogLevel.Information, Message = "Ingestion job {JobId} was retried by its uploader; it starts again at {Stage} (processes its file: {OwnsSourceFile})")]
  private static partial void LogRestarted(ILogger logger, Guid jobId, IngestionStage stage, bool ownsSourceFile);
}