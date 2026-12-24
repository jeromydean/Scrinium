using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// The <see cref="IngestionStage.Convert"/> stage (CONV-1): converts an original without fixed pages
/// (DOCX, XLSX, TXT, …) to PDF, stores the PDF as a new blob and records it as the original's
/// <see cref="SourceFileStatus.Pending"/> conversion, which the next stages split, mark ready and point
/// sheets at. The conversion row and the move to the next stage commit together. A PDF blob that ends up
/// with no row (lease lost, a failure after the upload) is deleted, best effort.
/// </summary>
/// <remarks>
/// One conversion takes at most the converter's time limit (<c>Http:Resilience:Conversion</c>, 150 s) plus
/// the blob upload, well inside <see cref="ProcessingOptions.LeaseDuration"/> (10 minutes), so the lease
/// can't run out during a normal conversion.
/// </remarks>
public sealed partial class ConvertStage
{
  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storage;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IIngestionJobRepository _jobs;
  private readonly IConversionInputPreparer _preparer;
  private readonly IDocumentConverter _converter;
  private readonly IIdGenerator _idGenerator;
  private readonly ProcessingOptions _options;
  private readonly ILogger<ConvertStage> _logger;

  /// <summary>Creates the stage.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public ConvertStage(
    ScriniumDbContext dbContext,
    IStorageService storage,
    ISourceFileRepository sourceFiles,
    IIngestionJobRepository jobs,
    IConversionInputPreparer preparer,
    IDocumentConverter converter,
    IIdGenerator idGenerator,
    IOptions<ProcessingOptions> options,
    ILogger<ConvertStage> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(preparer);
    ArgumentNullException.ThrowIfNull(converter);
    ArgumentNullException.ThrowIfNull(idGenerator);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _dbContext = dbContext;
    _storage = storage;
    _sourceFiles = sourceFiles;
    _jobs = jobs;
    _preparer = preparer;
    _converter = converter;
    _idGenerator = idGenerator;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>Runs the stage for a job this worker holds.</summary>
  /// <exception cref="IngestionRejectedException">The file is missing, must not be converted, or can't be converted.</exception>
  public async Task<StageOutcome> RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SourceFile original = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct)
      ?? throw new IngestionRejectedException("The uploaded file no longer exists.");

    using (ConvertedDocument pdf = await ConvertAsync(original, ct))
    {
      pdf.Content.Position = 0;
      string contentHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(pdf.Content, ct));
      pdf.Content.Position = 0;
      Identity conversionId = _idGenerator.NewId();
      string blobKey = SourceFileKeys.For(conversionId);
      await _storage.PutBlobAsync(blobKey, pdf.Content, ContentTypes.Pdf, ct);

      try
      {
        return await CommitAsync(job, worker, SourceFile.CreateConversion(conversionId, original, blobKey, pdf.Length, contentHash), ct);
      }
      catch (Exception)
      {
        // Nothing was committed; remove the PDF no row refers to.
        await DeleteBlobAsync(blobKey);
        throw;
      }
    }
  }

  private async Task<ConvertedDocument> ConvertAsync(SourceFile original, CancellationToken ct)
  {
    using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, original, ct))
    {
      ReadOnlyMemory<byte> stored = content.TryGetBuffer(out ArraySegment<byte> buffer) ? buffer : content.ToArray();
      ReadOnlyMemory<byte> input = _preparer.Prepare(stored, original.ContentType);
      using (Stream inputStream = OpenRead(input))
      {
        return await _converter.ConvertToPdfAsync(inputStream, ContentTypes.ConversionExtension(original.ContentType), ct);
      }
    }
  }

  private async Task<StageOutcome> CommitAsync(IngestionJob job, string worker, SourceFile conversion, CancellationToken ct)
  {
    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      await _sourceFiles.AddAsync(conversion, ct);
      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStage.Convert, "Converted to PDF", _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        await DeleteBlobAsync(conversion.BlobKey);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }

  private static MemoryStream OpenRead(ReadOnlyMemory<byte> bytes) =>
    MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> segment) && segment.Array is not null
      ? new MemoryStream(segment.Array, segment.Offset, segment.Count, writable: false)
      : new MemoryStream(bytes.ToArray(), writable: false);

  private async Task DeleteBlobAsync(string blobKey)
  {
    try
    {
      await _storage.DeleteBlobAsync(blobKey, CancellationToken.None);
    }
    catch (Exception ex)
    {
      // Best effort: the stage's own outcome or failure is what counts.
      LogBlobCleanupFailed(_logger, ex, blobKey);
    }
  }

  [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete the orphaned conversion blob {BlobKey}")]
  private static partial void LogBlobCleanupFailed(ILogger logger, Exception exception, string blobKey);
}