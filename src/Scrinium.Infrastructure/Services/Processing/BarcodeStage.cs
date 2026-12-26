using System.Globalization;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>
/// The <see cref="IngestionStage.Barcodes"/> stage (ING-8): reads the barcodes on every page of the file whose pages became
/// sheets (<see cref="PagesFile"/>) and stores them with the job's advance, in one transaction. It runs before
/// <see cref="OcrStage"/>, which marks the file ready: later uploads of the same content reuse a ready file as it is.
/// </summary>
/// <remarks>
/// Pages are read <see cref="PagesPerRead"/> at a time, one read after another, and the lease is renewed after each. Barcodes
/// never fail an upload: when a read fails, its pages are read again one by one, and a page that fails again is logged and has
/// no barcodes. Values are never logged or put in the timeline, only counts: a barcode can hold a person's number.
/// </remarks>
public sealed partial class BarcodeStage
{
  /// <summary>How many pages one child process reads: enough to make starting it cheap, few enough to stay far from its time limit.</summary>
  public const int PagesPerRead = 20;

  private readonly ScriniumDbContext _dbContext;
  private readonly IStorageService _storage;
  private readonly ISourceFileRepository _sourceFiles;
  private readonly IIngestionJobRepository _jobs;
  private readonly IPageBarcodeReader _reader;
  private readonly ProcessingOptions _options;
  private readonly ILogger<BarcodeStage> _logger;

  /// <summary>Creates the stage.</summary>
  /// <exception cref="ArgumentNullException">A dependency is null.</exception>
  public BarcodeStage(
    ScriniumDbContext dbContext,
    IStorageService storage,
    ISourceFileRepository sourceFiles,
    IIngestionJobRepository jobs,
    IPageBarcodeReader reader,
    IOptions<ProcessingOptions> options,
    ILogger<BarcodeStage> logger)
  {
    ArgumentNullException.ThrowIfNull(dbContext);
    ArgumentNullException.ThrowIfNull(storage);
    ArgumentNullException.ThrowIfNull(sourceFiles);
    ArgumentNullException.ThrowIfNull(jobs);
    ArgumentNullException.ThrowIfNull(reader);
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(logger);
    _dbContext = dbContext;
    _storage = storage;
    _sourceFiles = sourceFiles;
    _jobs = jobs;
    _reader = reader;
    _options = options.Value;
    _logger = logger;
  }

  /// <summary>Runs the stage for a job this worker holds.</summary>
  /// <exception cref="IngestionRejectedException">The file is missing.</exception>
  /// <exception cref="InvalidOperationException">The file has no page count or needs a conversion it does not have (Split did not run).</exception>
  public async Task<StageOutcome> RunAsync(IngestionJob job, string worker, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(job);
    ArgumentException.ThrowIfNullOrWhiteSpace(worker);

    SourceFile file = await _sourceFiles.GetByIdAsync(job.SourceFileId, ct)
      ?? throw new IngestionRejectedException("The uploaded file no longer exists.");
    SourceFile pagesFile = await PagesFile.GetAsync(_sourceFiles, file, ct);

    List<FoundBarcode> found = [];
    int unreadable = 0;
    if (_options.Barcodes.Enabled)
    {
      int pageCount = pagesFile.PageCount
        ?? throw new InvalidOperationException($"Source file {pagesFile.Id} has no page count at the Barcodes stage.");
      if (await ReadPagesAsync(job, worker, pagesFile, pageCount, found, ct) is not { } failedPages)
      {
        return StageOutcome.LeaseLost;
      }

      unreadable = failedPages;
      LogBarcodesRead(_logger, found.Count, pagesFile.Id.Value, pageCount);
    }

    List<PageBarcode> rows = found
      .GroupBy(b => b.SourceIndex)
      .SelectMany(page => page.Select((b, ordinal) => PageBarcode.Create(pagesFile.Id, b.SourceIndex, ordinal, b.Type, b.Value, b.Corners)))
      .ToList();

    using (IDbContextTransaction transaction = await _dbContext.Database.BeginTransactionAsync(ct))
    {
      // Replaced even when empty, so an upload that is retried never keeps the barcodes of an earlier attempt.
      await _sourceFiles.ReplacePageBarcodesAsync(pagesFile.Id, rows, ct);
      if (!await _jobs.AdvanceAsync(job.Id, worker, IngestionStage.Barcodes, Detail(rows, unreadable), _options.LeaseDuration, ct))
      {
        await transaction.RollbackAsync(CancellationToken.None);
        return StageOutcome.LeaseLost;
      }

      await transaction.CommitAsync(ct);
      return StageOutcome.Advanced;
    }
  }

  // Reads every page into found. Returns how many pages could not be read, or null when the lease was lost.
  private async Task<int?> ReadPagesAsync(IngestionJob job, string worker, SourceFile pagesFile, int pageCount, List<FoundBarcode> found, CancellationToken ct)
  {
    IReadOnlyList<BarcodeType> types = _options.Barcodes.TypesToRead();
    int unreadable = 0;
    int done = 0;
    using (MemoryStream content = await SourceBlobs.ReadAsync(_storage, pagesFile, ct))
    {
      foreach (int[] pages in Enumerable.Range(0, pageCount).Chunk(PagesPerRead))
      {
        if (await ReadAsync(content, pages, types, ct) is { } barcodes)
        {
          found.AddRange(barcodes);
        }
        else
        {
          foreach (int page in pages)
          {
            // A single page has just been tried on its own.
            if (pages.Length > 1 && await ReadAsync(content, [page], types, ct) is { } ofPage)
            {
              found.AddRange(ofPage);
            }
            else
            {
              unreadable++;
              LogPageUnreadable(_logger, page + 1, pagesFile.Id.Value);
            }

            // After every page: each may have taken the child process's whole time limit.
            if (!await _jobs.RenewLeaseAsync(job.Id, worker, _options.LeaseDuration, ct))
            {
              return null;
            }
          }
        }

        done += pages.Length;
        if (!await _jobs.RenewLeaseAsync(job.Id, worker, _options.LeaseDuration, ct)
          || !await _jobs.ReportProgressAsync(job.Id, worker, done, pageCount, ct))
        {
          return null;
        }
      }
    }

    return unreadable;
  }

  private Task<IReadOnlyList<FoundBarcode>?> ReadAsync(MemoryStream content, IReadOnlyList<int> pages, IReadOnlyList<BarcodeType> types, CancellationToken ct)
  {
    content.Position = 0;
    return _reader.ReadAsync(content, pages, types, ct);
  }

  // The timeline's note: counts only.
  private string Detail(List<PageBarcode> barcodes, int unreadable)
  {
    if (!_options.Barcodes.Enabled)
    {
      return "Reading barcodes is turned off";
    }

    int pages = barcodes.Select(b => b.SourceIndex).Distinct().Count();
    string detail = barcodes.Count == 0
      ? "No barcodes found"
      : string.Create(CultureInfo.InvariantCulture, $"Found {Count(barcodes.Count, "barcode")} on {Count(pages, "page")}");
    return unreadable == 0
      ? detail
      : string.Create(CultureInfo.InvariantCulture, $"{detail}; {Count(unreadable, "page")} could not be read");
  }

  private static string Count(int count, string noun) =>
    string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");

  [LoggerMessage(Level = LogLevel.Information, Message = "Found {BarcodeCount} barcodes in source file {SourceFileId}, which has {PageCount} pages")]
  private static partial void LogBarcodesRead(ILogger logger, int barcodeCount, Guid sourceFileId, int pageCount);

  [LoggerMessage(Level = LogLevel.Warning, Message = "The barcodes on page {PageNumber} of source file {SourceFileId} could not be read; it is stored without barcodes")]
  private static partial void LogPageUnreadable(ILogger logger, int pageNumber, Guid sourceFileId);
}