using System.Globalization;
using System.Text;
using Scrinium.Client;
using Scrinium.Client.Api;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>The document a live run uploads and then looks at through the window.</summary>
/// <param name="BundleId">The new bundle (its root sheet's id).</param>
/// <param name="DocumentNumber">The new bundle's document number, from the bundle sheet list.</param>
/// <param name="RunId">A word found in the file name and in every page's text, so a search finds only this upload.</param>
/// <param name="FileName">The uploaded file's name.</param>
/// <param name="SheetCount">How many sheets the server made of it.</param>
public sealed record LiveUpload(Guid BundleId, long DocumentNumber, string RunId, string FileName, int SheetCount)
{
  /// <summary>How long the Worker may take to index the upload.</summary>
  public static readonly TimeSpan IndexTimeout = TimeSpan.FromSeconds(60);

  private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

  /// <summary>
  /// The file name for a run. The hyphen after the run id matters: Solr's tokenizer keeps
  /// <c>&lt;id&gt;.pdf</c> as one word, so the id would not be found on its own.
  /// </summary>
  public static string FileNameFor(string runId) =>
    string.Format(CultureInfo.InvariantCulture, "scrinium-live-{0}-check.pdf", runId);

  /// <summary>A small, obviously synthetic PDF-like file that names the run.</summary>
  public static byte[] SyntheticPdf(string runId) =>
    Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture, "%PDF-1.4\n% Scrinium UI live check {0}\n%%EOF\n", runId));

  /// <summary>
  /// Uploads the run's file, reads its document number and how many sheets it became, and waits until a search for the run id
  /// finds the bundle (the Worker has indexed it; search returns one hit per bundle).
  /// </summary>
  /// <param name="apiClient">The signed-in API client.</param>
  /// <param name="runId">A unique word for this run, letters and digits only.</param>
  /// <param name="timeProvider">The clock used for waiting.</param>
  /// <param name="ct">Cancels the upload and the waiting.</param>
  /// <exception cref="ScriniumApiException">An API call failed.</exception>
  /// <exception cref="LiveCheckFailedException">The upload has no sheets, or was not indexed within <see cref="IndexTimeout"/>.</exception>
  public static async Task<LiveUpload> CreateAsync(IScriniumApiClient apiClient, string runId, TimeProvider timeProvider, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentException.ThrowIfNullOrWhiteSpace(runId);
    ArgumentNullException.ThrowIfNull(timeProvider);

    string fileName = FileNameFor(runId);
    Guid bundleId;
    using (MemoryStream content = new(SyntheticPdf(runId)))
    {
      bundleId = await apiClient.UploadAsync(content, fileName, "application/pdf", ct);
    }

    BundleSheets bundle = await apiClient.GetBundleSheetsAsync(bundleId, ct);
    if (bundle.Sheets.Count == 0)
    {
      throw new LiveCheckFailedException($"The upload {fileName} has no sheets.");
    }

    DateTimeOffset deadline = timeProvider.GetUtcNow() + IndexTimeout;
    while (true)
    {
      SearchPage page = await apiClient.SearchAsync(runId, SearchFilters.None, 0, 1, ct);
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
}