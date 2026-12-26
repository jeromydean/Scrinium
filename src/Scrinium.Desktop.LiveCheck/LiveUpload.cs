using System.Globalization;
using System.Text;
using Scrinium.Client;
using Scrinium.Client.Api;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>The document a live run uploads and then looks at through the window.</summary>
/// <param name="BundleId">The new bundle.</param>
/// <param name="DocumentNumber">The new bundle's document number, from the bundle sheet list.</param>
/// <param name="RunId">A word found in the file name and in every page's text, so a search finds only this upload.</param>
/// <param name="FileName">The uploaded file's name.</param>
/// <param name="SheetCount">How many sheets the server made of it.</param>
public sealed record LiveUpload(Guid BundleId, long DocumentNumber, string RunId, string FileName, int SheetCount)
{
  /// <summary>How long the processing worker may take to make the upload's sheets.</summary>
  public static readonly TimeSpan ProcessingTimeout = TimeSpan.FromSeconds(60);

  /// <summary>How long the Worker may take to index the upload.</summary>
  public static readonly TimeSpan IndexTimeout = TimeSpan.FromSeconds(60);

  private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

  /// <summary>
  /// The file name for a run. The hyphen after the run id matters: the index's standard tokenizer keeps
  /// <c>&lt;id&gt;.pdf</c> as one word, so the id would not be found on its own.
  /// </summary>
  public static string FileNameFor(string runId) =>
    string.Format(CultureInfo.InvariantCulture, "scrinium-live-{0}-check.pdf", runId);

  /// <summary>
  /// The file name for a run's DOCX (CONV-1c). The hyphen after the run id matters: the index's standard tokenizer
  /// keeps <c>&lt;id&gt;.docx</c> as one word, so the id would not be found on its own.
  /// </summary>
  public static string FileNameForDocx(string runId) =>
    string.Format(CultureInfo.InvariantCulture, "scrinium-live-{0}-check.docx", runId);

  /// <summary>How many pages <see cref="SyntheticDocx"/> has.</summary>
  public const int DocxPageCount = 3;

  /// <summary>
  /// A small, valid, obviously synthetic DOCX of <see cref="DocxPageCount"/> pages (each on its own page
  /// break) that names the run on every page (<see cref="Ingestion.Conversion.SyntheticDocx.CreateDocument"/>). The processing
  /// worker converts it to PDF (CONV-1) before it is split.
  /// </summary>
  public static byte[] SyntheticDocx(string runId) =>
    Ingestion.Conversion.SyntheticDocx.CreateDocument(Enumerable.Range(1, DocxPageCount)
      .Select(page => string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0} - page {1}", runId, page))
      .ToList());

  /// <summary>How many pages <see cref="SyntheticPdf"/> has.</summary>
  public const int PageCount = 3;

  /// <summary>
  /// A small, valid, obviously synthetic PDF of <see cref="PageCount"/> pages that names the run on every page. Each page has its
  /// own background color and a large page number (<see cref="Ingestion.Rendering.SyntheticPdf.CreateDocument"/>), so the
  /// thumbnails differ.
  /// </summary>
  public static byte[] SyntheticPdf(string runId) =>
    Ingestion.Rendering.SyntheticPdf.CreateDocument(Enumerable.Range(1, PageCount)
      .Select(page => (IReadOnlyList<string>)
      [
        string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId),
        string.Format(CultureInfo.InvariantCulture, "Synthetic page {0}", page),
      ])
      .ToList());

  /// <summary>
  /// The word <see cref="SyntheticPdfWithWordOnPage2"/> puts on page 2 only: the run id behind a prefix, so it is one
  /// token of its own that neither the file name nor the other pages contain.
  /// </summary>
  public static string PageTwoWordFor(string runId) => "pagetwo" + runId;

  /// <summary>
  /// Like <see cref="SyntheticPdf"/> (<see cref="PageCount"/> pages, each naming the run), but page 2 alone also holds
  /// <see cref="PageTwoWordFor"/> in its text layer (ING-5), so a search for that word can only match page 2's text.
  /// </summary>
  public static byte[] SyntheticPdfWithWordOnPage2(string runId) =>
    Ingestion.Rendering.SyntheticPdf.CreateDocument(PageLinesWithWordOnPage2(runId));

  /// <summary>The text lines of each page of <see cref="SyntheticPdfWithWordOnPage2"/>.</summary>
  public static IReadOnlyList<IReadOnlyList<string>> PageLinesWithWordOnPage2(string runId) =>
    Enumerable.Range(1, PageCount)
      .Select(page => page == 2
        ? (IReadOnlyList<string>)
        [
          string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId),
          string.Format(CultureInfo.InvariantCulture, "The word {0} is only here", PageTwoWordFor(runId)),
        ]
        :
        [
          string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId),
          string.Format(CultureInfo.InvariantCulture, "Synthetic page {0}", page),
        ])
      .ToList();

  /// <summary>The pages (1-based) of <see cref="SyntheticPdfWithFindWord"/> that hold <see cref="FindWordFor"/>.</summary>
  public static readonly IReadOnlyList<int> FindWordPages = [1, 3];

  /// <summary>
  /// The word <see cref="SyntheticPdfWithFindWord"/> puts on pages 1 and 3 only (UI-18): the run id behind a prefix, so it is one
  /// token of its own that neither the file name nor page 2 contains.
  /// </summary>
  public static string FindWordFor(string runId) => "findword" + runId;

  /// <summary>
  /// Like <see cref="SyntheticPdf"/> (<see cref="PageCount"/> pages, each naming the run), but the pages in <see cref="FindWordPages"/>
  /// also hold <see cref="FindWordFor"/> in their text layer, so a search lists those pages and find in the document moves between them.
  /// </summary>
  public static byte[] SyntheticPdfWithFindWord(string runId) =>
    Ingestion.Rendering.SyntheticPdf.CreateDocument(PageLinesWithFindWord(runId));

  /// <summary>The text lines of each page of <see cref="SyntheticPdfWithFindWord"/>.</summary>
  public static IReadOnlyList<IReadOnlyList<string>> PageLinesWithFindWord(string runId) =>
    Enumerable.Range(1, PageCount)
      .Select(page => (IReadOnlyList<string>)
      [
        string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId),
        FindWordPages.Contains(page)
          ? string.Format(CultureInfo.InvariantCulture, "Page {0} holds the word {1}", page, FindWordFor(runId))
          : string.Format(CultureInfo.InvariantCulture, "Synthetic page {0}", page),
      ])
      .ToList();

  /// <summary>The pages (1-based) of <see cref="SyntheticPdfWithSplitWords"/> that hold one of <see cref="SplitWordsFor"/>.</summary>
  public static readonly IReadOnlyList<int> SplitWordPages = [2, 3];

  /// <summary>
  /// The two words <see cref="SyntheticPdfWithSplitWords"/> puts on different pages (SEARCH-24), the first on page 2 and the second on
  /// page 3: the run id behind a prefix, so neither is in the file name or on page 1.
  /// </summary>
  public static (string First, string Second) SplitWordsFor(string runId) => ("splitone" + runId, "splittwo" + runId);

  /// <summary>Like <see cref="SyntheticPdf"/>, but pages 2 and 3 each hold one of <see cref="SplitWordsFor"/>, so no page has both.</summary>
  public static byte[] SyntheticPdfWithSplitWords(string runId) =>
    Ingestion.Rendering.SyntheticPdf.CreateDocument(PageLinesWithSplitWords(runId));

  /// <summary>The text lines of each page of <see cref="SyntheticPdfWithSplitWords"/>.</summary>
  public static IReadOnlyList<IReadOnlyList<string>> PageLinesWithSplitWords(string runId)
  {
    (string first, string second) = SplitWordsFor(runId);
    return Enumerable.Range(1, PageCount)
      .Select(page => (IReadOnlyList<string>)
      [
        string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId),
        page switch
        {
          2 => string.Format(CultureInfo.InvariantCulture, "The word {0} is only here", first),
          3 => string.Format(CultureInfo.InvariantCulture, "The word {0} is only here", second),
          _ => string.Format(CultureInfo.InvariantCulture, "Synthetic page {0}", page),
        },
      ])
      .ToList();
  }

  /// <summary>
  /// Uploads the run's PDF, waits until the processing worker reports it <see cref="UploadProcessingState.Ready"/>, reads its
  /// document number and how many sheets it became, and waits until a search for the run id finds the bundle (the Worker has
  /// indexed it; search returns one hit per bundle).
  /// </summary>
  /// <param name="apiClient">The signed-in API client.</param>
  /// <param name="runId">A unique word for this run, letters and digits only.</param>
  /// <param name="timeProvider">The clock used for waiting.</param>
  /// <param name="ct">Cancels the upload and the waiting.</param>
  /// <exception cref="ScriniumApiException">An API call failed.</exception>
  /// <exception cref="LiveCheckFailedException">
  /// Processing failed or took longer than <see cref="ProcessingTimeout"/>, the upload has no sheets, or it was not indexed within
  /// <see cref="IndexTimeout"/>.
  /// </exception>
  public static async Task<LiveUpload> CreateAsync(IScriniumApiClient apiClient, string runId, TimeProvider timeProvider, CancellationToken ct)
  {
    return await CreateAsync(apiClient, runId, FileNameFor(runId), SyntheticPdf(runId), "application/pdf", timeProvider, ct);
  }

  /// <summary>
  /// Uploads <paramref name="content"/> under <paramref name="fileName"/>, waits until the processing worker reports it
  /// <see cref="UploadProcessingState.Ready"/>, reads its document number and how many sheets it became, and waits until a
  /// search for the run id finds the bundle (the Worker has indexed it; search returns one hit per bundle). Used for formats
  /// converted to PDF before splitting (CONV-1), as well as PDF itself.
  /// </summary>
  /// <param name="apiClient">The signed-in API client.</param>
  /// <param name="runId">A unique word for this run, letters and digits only.</param>
  /// <param name="fileName">The uploaded file's name.</param>
  /// <param name="content">The file's bytes.</param>
  /// <param name="mimeType">The file's declared content type.</param>
  /// <param name="timeProvider">The clock used for waiting.</param>
  /// <param name="ct">Cancels the upload and the waiting.</param>
  /// <exception cref="ScriniumApiException">An API call failed.</exception>
  /// <exception cref="LiveCheckFailedException">
  /// Processing failed or took longer than <see cref="ProcessingTimeout"/>, the upload has no sheets, or it was not indexed within
  /// <see cref="IndexTimeout"/>.
  /// </exception>
  public static Task<LiveUpload> CreateAsync(IScriniumApiClient apiClient, string runId, string fileName, byte[] content, string mimeType, TimeProvider timeProvider, CancellationToken ct) =>
    CreateAsync(apiClient, runId, fileName, content, mimeType, UploadChoice.None, timeProvider, ct);

  /// <summary>
  /// As <see cref="CreateAsync(IScriniumApiClient, string, string, byte[], string, TimeProvider, CancellationToken)"/>, with a
  /// document type and tags chosen for the upload (POC-5, used by the <c>facets</c> check).
  /// </summary>
  /// <param name="apiClient">The signed-in API client.</param>
  /// <param name="runId">A unique word for this run, letters and digits only.</param>
  /// <param name="fileName">The uploaded file's name.</param>
  /// <param name="content">The file's bytes.</param>
  /// <param name="mimeType">The file's declared content type.</param>
  /// <param name="choice">The document type and tags the upload gets.</param>
  /// <param name="timeProvider">The clock used for waiting.</param>
  /// <param name="ct">Cancels the upload and the waiting.</param>
  /// <exception cref="ScriniumApiException">An API call failed.</exception>
  /// <exception cref="LiveCheckFailedException">
  /// Processing failed or took longer than <see cref="ProcessingTimeout"/>, the upload has no sheets, or it was not indexed within
  /// <see cref="IndexTimeout"/>.
  /// </exception>
  public static async Task<LiveUpload> CreateAsync(IScriniumApiClient apiClient, string runId, string fileName, byte[] content, string mimeType, UploadChoice choice, TimeProvider timeProvider, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(choice);
    ArgumentException.ThrowIfNullOrWhiteSpace(runId);
    ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
    ArgumentNullException.ThrowIfNull(timeProvider);

    UploadAccepted accepted;
    using (MemoryStream ms = new(content))
    {
      accepted = await apiClient.UploadAsync(ms, fileName, mimeType, choice, ct);
    }

    Guid bundleId = accepted.BundleId;
    await WaitUntilProcessedAsync(apiClient, accepted, fileName, timeProvider, ct);
    BundleSheets bundle = await apiClient.GetBundleSheetsAsync(bundleId, ct);
    if (bundle.Sheets.Count == 0)
    {
      throw new LiveCheckFailedException($"The upload {fileName} has no sheets.");
    }

    DateTimeOffset deadline = timeProvider.GetUtcNow() + IndexTimeout;
    while (true)
    {
      SearchPage page = await apiClient.SearchAsync(runId, SearchFilters.None, SearchSort.Relevance, 0, 1, ct);
      if (page.Hits.Any(h => h.BundleId == bundleId))
      {
        return new LiveUpload(bundleId, bundle.DocumentNumber, runId, fileName, bundle.Sheets.Count);
      }

      if (timeProvider.GetUtcNow() >= deadline)
      {
        throw new LiveCheckFailedException(string.Format(
          CultureInfo.InvariantCulture,
          "Search did not find {0} (document {1}) after {2} s. Is the Worker running?",
          fileName,
          bundle.DocumentNumber,
          IndexTimeout.TotalSeconds));
      }

      await Task.Delay(PollInterval, timeProvider, ct);
    }
  }

  private static async Task WaitUntilProcessedAsync(
    IScriniumApiClient apiClient,
    UploadAccepted accepted,
    string fileName,
    TimeProvider timeProvider,
    CancellationToken ct)
  {
    DateTimeOffset deadline = timeProvider.GetUtcNow() + ProcessingTimeout;
    while (true)
    {
      UploadStatus status = await apiClient.GetUploadStatusAsync(accepted.JobId, ct);
      switch (status.State)
      {
        case UploadProcessingState.Ready:
          return;
        case UploadProcessingState.Failed:
          throw new LiveCheckFailedException($"Processing {fileName} (document {accepted.DocumentNumber}) failed: {status.Error}");
        default:
          break;
      }

      if (timeProvider.GetUtcNow() >= deadline)
      {
        throw new LiveCheckFailedException(string.Format(
          CultureInfo.InvariantCulture,
          "{0} (document {1}) was still processing after {2} s. Is the processing worker running?",
          fileName,
          accepted.DocumentNumber,
          ProcessingTimeout.TotalSeconds));
      }

      await Task.Delay(PollInterval, timeProvider, ct);
    }
  }
}