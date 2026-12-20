using Scrinium.Client.Api;

namespace Scrinium.Client;

/// <summary>Calls the Scrinium API.</summary>
public interface IScriniumApiClient
{
  /// <summary>Checks whether the API can be reached and whether it needs a signed-in user.</summary>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<ApiStatus> ProbeAsync(CancellationToken ct = default);

  /// <summary>Returns one page of the bundles the signed-in user may see that match, one hit per bundle.</summary>
  /// <param name="query">The search text; empty matches everything.</param>
  /// <param name="filters">The structured filters; <see cref="SearchFilters.None"/> for none.</param>
  /// <param name="offset">The index of the first hit, 0 to 10000.</param>
  /// <param name="limit">The page size, 1 to 100.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<SearchPage> SearchAsync(string query, SearchFilters filters, int offset, int limit, CancellationToken ct = default);

  /// <summary>Uploads one file as a new bundle.</summary>
  /// <param name="content">The file's bytes.</param>
  /// <param name="fileName">The file's name, e.g. <c>Invoice.pdf</c>.</param>
  /// <param name="contentType">The file's media type, e.g. <c>application/pdf</c>.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <returns>The id of the new bundle.</returns>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<Guid> UploadAsync(Stream content, string fileName, string contentType, CancellationToken ct = default);

  /// <summary>Returns a bundle's sheets, the root first, then its children by sequence number.</summary>
  /// <param name="bundleId">The bundle (its root sheet's id).</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<BundleSheets> GetBundleSheetsAsync(Guid bundleId, CancellationToken ct = default);

  /// <summary>Downloads a sheet's page: a single-page PDF of at most 50 MB.</summary>
  /// <param name="sheetId">The sheet.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <returns>The PDF's bytes.</returns>
  /// <exception cref="ScriniumApiException">The call failed or the page is too large; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<byte[]> GetPagePdfAsync(Guid sheetId, CancellationToken ct = default);

  /// <summary>Downloads a sheet's thumbnail: an image of at most 2 MB.</summary>
  /// <param name="sheetId">The sheet.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <returns>The image's bytes.</returns>
  /// <exception cref="ScriniumApiException">The call failed or the thumbnail is too large; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<byte[]> GetThumbnailAsync(Guid sheetId, CancellationToken ct = default);
}