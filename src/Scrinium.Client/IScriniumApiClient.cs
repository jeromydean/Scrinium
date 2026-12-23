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
  /// <param name="sort">The order of the results.</param>
  /// <param name="offset">The index of the first hit, 0 to 10000.</param>
  /// <param name="limit">The page size, 1 to 100.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<SearchPage> SearchAsync(string query, SearchFilters filters, SearchSort sort, int offset, int limit, CancellationToken ct = default);

  /// <summary>
  /// Returns the pages of one document that match the query (find in the document, UI-18): a search filtered to the
  /// document's number that asks for up to <see cref="FindMatchingPagesLimit"/> matching pages. The one hit's
  /// <see cref="SearchHit.MatchingPages"/> lists them in page order; no hit means nothing matched.
  /// </summary>
  /// <param name="query">The search text, as for <see cref="SearchAsync"/>.</param>
  /// <param name="documentNumber">The document's number.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<SearchPage> FindInDocumentAsync(string query, long documentNumber, CancellationToken ct = default);

  /// <summary>How many matching pages <see cref="FindInDocumentAsync"/> asks for: the API's largest <c>pages</c>.</summary>
  public const int FindMatchingPagesLimit = 1000;

  /// <summary>Uploads one file as a new bundle. The server stores it and makes its sheets afterwards.</summary>
  /// <param name="content">The file's bytes.</param>
  /// <param name="fileName">The file's name, e.g. <c>Invoice.pdf</c>.</param>
  /// <param name="contentType">The file's media type, e.g. <c>application/pdf</c>.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <returns>The upload's job, the new bundle and its document number.</returns>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<UploadAccepted> UploadAsync(Stream content, string fileName, string contentType, CancellationToken ct = default);

  /// <summary>Returns how far the server is with an accepted upload.</summary>
  /// <param name="jobId">The upload's job, from <see cref="UploadAccepted.JobId"/>.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">
  /// The call failed; the message can be shown to the user. Its status code is
  /// <see cref="System.Net.HttpStatusCode.NotFound"/> when the upload is unknown or no longer visible to the user.
  /// </exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<UploadStatus> GetUploadStatusAsync(Guid jobId, CancellationToken ct = default);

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

  /// <summary>Returns what the inspector shows about a bundle (UI-14): facts, files, text sources and access counts.</summary>
  /// <param name="bundleId">The bundle.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<BundleDetails> GetBundleDetailsAsync(Guid bundleId, CancellationToken ct = default);

  /// <summary>Returns the metadata pairs of a bundle's original files (UI-14).</summary>
  /// <param name="bundleId">The bundle.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<BundleMetadata> GetBundleMetadataAsync(Guid bundleId, CancellationToken ct = default);

  /// <summary>Returns a sheet's page text and where it came from (UI-14).</summary>
  /// <param name="sheetId">The sheet.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<SheetText> GetSheetTextAsync(Guid sheetId, CancellationToken ct = default);

  /// <summary>Asks how far the search index has caught up (<c>GET /api/status/index</c>, UI-29).</summary>
  /// <exception cref="ScriniumApiException">The API can't be reached or answered with an error.</exception>
  Task<IndexStatus> GetIndexStatusAsync(CancellationToken ct = default);

  /// <summary>Lists the uploads the user may see, newest first (<c>GET /api/uploads</c>, UI-20).</summary>
  /// <param name="filter">Which uploads.</param>
  /// <param name="after">The previous page's <see cref="UploadList.NextCursor"/>, or <c>null</c> for the first page.</param>
  /// <param name="limit">The most uploads to return (1 to 100).</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  Task<UploadList> ListUploadsAsync(UploadListFilter filter, string? after, int limit, CancellationToken ct = default);

  /// <summary>Returns one upload with its timeline (<c>GET /api/uploads/{jobId}</c>, UI-20).</summary>
  /// <exception cref="ScriniumApiException">The call failed (404 when the user may not see it).</exception>
  Task<UploadDetails> GetUploadAsync(Guid jobId, CancellationToken ct = default);

  /// <summary>Retries a failed upload of the user's (<c>POST /api/uploads/{jobId}/retry</c>, UI-20).</summary>
  /// <returns>The upload, restarted.</returns>
  /// <exception cref="ScriniumApiException">The call failed; the message says why (e.g. it is no longer failed).</exception>
  Task<UploadEntry> RetryUploadAsync(Guid jobId, CancellationToken ct = default);

  /// <summary>Returns a bundle's ACL entries (<c>GET /api/bundles/{id}/access</c>, SEC-1); needs Manage.</summary>
  /// <exception cref="ScriniumApiException">The call failed (403 without Manage).</exception>
  Task<BundleAccess> GetBundleAccessAsync(Guid bundleId, CancellationToken ct = default);

  /// <summary>
  /// Replaces a bundle's ACL (<c>PUT /api/bundles/{id}/access</c>, SEC-1): <paramref name="entries"/> lists every
  /// entry to keep or add with its level; <paramref name="remove"/> names entries from other sources (upload defaults) to drop.
  /// </summary>
  /// <returns>The entries after the change.</returns>
  /// <exception cref="ScriniumApiException">The call failed; the message says why (e.g. someone must keep Manage).</exception>
  Task<BundleAccess> UpdateBundleAccessAsync(Guid bundleId, IReadOnlyList<AccessChange> entries, IReadOnlyList<Guid> remove, CancellationToken ct = default);

  /// <summary>Finds people and groups by name (<c>GET /api/principals</c>, SEC-1).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<PrincipalSummary>> SearchPrincipalsAsync(string query, int limit, CancellationToken ct = default);

  /// <summary>Registers a provider group by its id, for a group nobody has signed in with yet (<c>POST /api/principals/groups</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<PrincipalSummary> RegisterGroupAsync(string groupId, CancellationToken ct = default);
}