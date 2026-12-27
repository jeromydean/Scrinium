using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;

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
  /// Returns the pages of one document that match the query, each with every word (find in the document, UI-18): a search filtered to the
  /// document's number that asks for up to <see cref="FindMatchingPagesLimit"/> matching pages. The one hit's
  /// <see cref="SearchHit.MatchingPages"/> lists them in page order; no hit means nothing matched.
  /// </summary>
  /// <param name="query">The search text, as for <see cref="SearchAsync"/>.</param>
  /// <param name="documentNumber">The document's number.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<SearchPage> FindInDocumentAsync(string query, long documentNumber, CancellationToken ct = default);

  /// <summary>
  /// Returns how many documents each filter option would match for this query and these filters (POC-6,
  /// <c>GET /api/search/facets</c>), each facet counted without its own filter, with the uploads histogram in the
  /// desktop's time zone.
  /// </summary>
  /// <param name="query">The search text, as for <see cref="SearchAsync"/>.</param>
  /// <param name="filters">The filters, as for <see cref="SearchAsync"/>.</param>
  /// <param name="limits">How many tags, uploaders and authors to count.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<SearchFacets> GetSearchFacetsAsync(string query, SearchFilters filters, FacetLimits limits, CancellationToken ct = default);

  /// <summary>How many matching pages <see cref="FindInDocumentAsync"/> asks for: the API's largest <c>pages</c>.</summary>
  public const int FindMatchingPagesLimit = 1000;

  /// <summary>Uploads one file as a new bundle. The server stores it and makes its sheets afterwards.</summary>
  /// <param name="content">The file's bytes.</param>
  /// <param name="fileName">The file's name, e.g. <c>Invoice.pdf</c>.</param>
  /// <param name="contentType">The file's media type, e.g. <c>application/pdf</c>.</param>
  /// <param name="choice">The document type and tags the new document gets (POC-5); <see cref="UploadChoice.None"/> for none.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <returns>The upload's job, the new bundle and its document number.</returns>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<UploadAccepted> UploadAsync(Stream content, string fileName, string contentType, UploadChoice choice, CancellationToken ct = default);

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

  /// <summary>Returns the documents most like a bundle by their page text (SEARCH-19), best first, never the bundle itself.</summary>
  /// <param name="bundleId">The bundle.</param>
  /// <param name="limit">How many documents to return, 1 to <see cref="SimilarLimit"/>.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is outside 1 to <see cref="SimilarLimit"/>.</exception>
  /// <exception cref="ScriniumApiException">The call failed; the message can be shown to the user.</exception>
  /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
  Task<SimilarDocuments> GetSimilarAsync(Guid bundleId, int limit, CancellationToken ct = default);

  /// <summary>The most documents <see cref="GetSimilarAsync"/> may ask for: the API's largest <c>limit</c>.</summary>
  public const int SimilarLimit = 50;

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

  /// <summary>
  /// Replaces a bundle's ACL as <see cref="UpdateBundleAccessAsync(Guid, IReadOnlyList{AccessChange}, IReadOnlyList{Guid}, CancellationToken)"/>
  /// does, and removes the rows <paramref name="removeRows"/> names by id (POC-5b: hand-off rows).
  /// </summary>
  /// <returns>The entries after the change.</returns>
  /// <exception cref="ScriniumApiException">The call failed; the message says why (e.g. the row comes from a tag).</exception>
  Task<BundleAccess> UpdateBundleAccessAsync(Guid bundleId, IReadOnlyList<AccessChange> entries, IReadOnlyList<Guid> remove, IReadOnlyList<Guid> removeRows, CancellationToken ct = default);

  /// <summary>Finds people and groups by name (<c>GET /api/principals</c>, SEC-1).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<PrincipalSummary>> SearchPrincipalsAsync(string query, int limit, CancellationToken ct = default);

  /// <summary>Registers a provider group by its id, for a group nobody has signed in with yet (<c>POST /api/principals/groups</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<PrincipalSummary> RegisterGroupAsync(string groupId, CancellationToken ct = default);

  /// <summary>Who the caller is and what they may do (<c>GET /api/me</c>, POC-4).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<UserProfile> GetMeAsync(CancellationToken ct = default);

  /// <summary>
  /// Saves a document's title and/or type against the version the caller has (<c>PATCH /api/bundles/{id}/properties</c>
  /// with <c>If-Match</c>, POC-5).
  /// </summary>
  /// <param name="bundleId">The document.</param>
  /// <param name="expectedVersion">The version the caller's values came from.</param>
  /// <param name="change">The fields to set.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <returns>The saved values, or on a stale version (412) the current ones with <see cref="BundlePropertiesSave.IsConflict"/>.</returns>
  /// <exception cref="ScriniumApiException">The call failed (404 and 403 included).</exception>
  Task<BundlePropertiesSave> UpdateBundlePropertiesAsync(Guid bundleId, long expectedVersion, BundlePropertiesChange change, CancellationToken ct = default);

  /// <summary>Adds a tag to a document (<c>PUT /api/bundles/{id}/tags/{tagId}</c>, POC-5); adding one already there succeeds.</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task AddBundleTagAsync(Guid bundleId, Guid tagId, CancellationToken ct = default);

  /// <summary>Removes a tag from a document (<c>DELETE /api/bundles/{id}/tags/{tagId}</c>, POC-5); removing one that's gone succeeds.</summary>
  /// <returns>The user's level afterwards and whether they may add it back (POC-5b), or <c>null</c> when the server sent no body.</returns>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<TagRemoval?> RemoveBundleTagAsync(Guid bundleId, Guid tagId, CancellationToken ct = default);

  /// <summary>
  /// What adding or removing an Access tag on one document changes (<c>GET /api/bundles/{id}/tags/{tagId}/effect</c>,
  /// POC-5b), the lines about the user first; empty for a Tag.
  /// </summary>
  /// <exception cref="ScriniumApiException">The call failed (404 when the document isn't visible).</exception>
  Task<IReadOnlyList<AccessTagEffectLine>> GetTagEffectAsync(Guid bundleId, Guid tagId, bool add, CancellationToken ct = default);

  /// <summary>What a bulk tag change would change, summed over the documents (<c>POST /api/bundles/tags/effect</c>, POC-5b).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<AccessTagEffectLine>> GetBulkTagEffectAsync(IReadOnlyList<Guid> bundleIds, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove, CancellationToken ct = default);

  /// <summary>Gets the active Access tags with their grants and the user's delegation (<c>GET /api/access-tags</c>, POC-5b).</summary>
  /// <param name="ifNoneMatch">The <c>ETag</c> of the copy the caller has, or <c>null</c>.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <returns>The list, or <c>null</c> when the caller's copy is current (304).</returns>
  /// <exception cref="ScriniumApiException">The API can't be reached or refused the request.</exception>
  Task<MetadataList<AccessTagSummary>?> GetAccessTagsAsync(string? ifNoneMatch, CancellationToken ct = default);

  /// <summary>The tags the user may add to a document, and why none (<c>GET /api/bundles/{id}/tags/addable</c>, POC-5).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<AddableTags> GetAddableTagsAsync(Guid bundleId, CancellationToken ct = default);

  /// <summary>
  /// Creates a tag from a picker (<c>POST /api/tags</c>, POC-5 decision 11). A name another tag has (case ignored)
  /// is not an error: the answer then carries that tag, which may be archived.
  /// </summary>
  /// <param name="name">The name, 1 to 50 characters.</param>
  /// <param name="color">The palette colour's name, e.g. <c>teal</c>.</param>
  /// <param name="ct">Cancels the call.</param>
  /// <exception cref="ScriniumApiException">The call failed, e.g. an invalid name (400).</exception>
  Task<TagCreated> CreateTagAsync(string name, string color, CancellationToken ct = default);

  /// <summary>Adds and removes tags on up to 100 documents (<c>POST /api/bundles/tags</c>, POC-5), one result per document.</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<BulkTagsResult>> ChangeTagsAsync(IReadOnlyList<Guid> bundleIds, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove, CancellationToken ct = default);

  /// <summary>Sets or clears the type of up to 100 documents (<c>POST /api/bundles/document-type</c>, POC-5), one result per document.</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<BulkTypeResult>> SetDocumentTypeAsync(IReadOnlyList<Guid> bundleIds, Guid? documentTypeId, CancellationToken ct = default);

  /// <summary>
  /// Sets the status, assignee, dates or type of up to 100 documents (<c>POST /api/bundles/properties</c>, WORK-1), one result
  /// per document. The title can't be set this way.
  /// </summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<BulkPropertiesAnswer> ChangePropertiesAsync(IReadOnlyList<Guid> bundleIds, BundlePropertiesChange change, CancellationToken ct = default);

  /// <summary>
  /// Finds the people and groups a document can be assigned to (<c>GET /api/bundles/{id}/assignees</c>, WORK-1), and whether each
  /// may open it. Needs Write on the document.
  /// </summary>
  /// <param name="bundleId">The document.</param>
  /// <param name="query">Part of a name; blank for the first ones by name.</param>
  /// <param name="limit">How many to return (1 to 50).</param>
  /// <param name="ct">Cancels the request.</param>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<BundleAssignee>> SearchAssigneesAsync(Guid bundleId, string query, int limit, CancellationToken ct = default);

  /// <summary>Asks which optional filters a document the user can see uses (<c>GET /api/search/used-filters</c>, WORK-1).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<UsedFilters> GetUsedFiltersAsync(CancellationToken ct = default);

  /// <summary>Gets every tag, archived ones included (<c>GET /api/tags</c>, POC-5).</summary>
  /// <param name="ifNoneMatch">The <c>ETag</c> of the copy the caller has, or <c>null</c>.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <returns>The list, or <c>null</c> when the caller's copy is current (304).</returns>
  /// <exception cref="ScriniumApiException">The API can't be reached or refused the request.</exception>
  Task<MetadataList<TagSummary>?> GetTagsAsync(string? ifNoneMatch, CancellationToken ct = default);

  /// <summary>Gets every document type, archived ones included (<c>GET /api/document-types</c>, POC-5).</summary>
  /// <param name="ifNoneMatch">The <c>ETag</c> of the copy the caller has, or <c>null</c>.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <returns>The list, or <c>null</c> when the caller's copy is current (304).</returns>
  /// <exception cref="ScriniumApiException">The API can't be reached or refused the request.</exception>
  Task<MetadataList<DocumentTypeSummary>?> GetDocumentTypesAsync(string? ifNoneMatch, CancellationToken ct = default);

  /// <summary>Gets every document status, archived ones included (<c>GET /api/statuses</c>, WORK-1).</summary>
  /// <param name="ifNoneMatch">The <c>ETag</c> of the copy the caller has, or <c>null</c>.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <returns>The list, or <c>null</c> when the caller's copy is current (304).</returns>
  /// <exception cref="ScriniumApiException">The API can't be reached or refused the request.</exception>
  Task<MetadataList<StatusSummary>?> GetStatusesAsync(string? ifNoneMatch, CancellationToken ct = default);

  /// <summary>Gets a list with use counts and creators, archived entries included (<c>GET /api/admin/tags</c> or <c>/document-types</c>, POC-5; needs <c>metadata.manage</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<AdminListEntry>> GetAdminListAsync(MetadataListKind kind, CancellationToken ct = default);

  /// <summary>Creates a list entry (<c>POST /api/admin/tags</c> or <c>/document-types</c>, POC-5).</summary>
  /// <exception cref="ScriniumApiException">The call failed, e.g. a name another entry has (409) or an invalid value (400).</exception>
  Task<AdminListEntry> CreateAdminListEntryAsync(MetadataListKind kind, ListEntryChange entry, CancellationToken ct = default);

  /// <summary>Changes a list entry's name, colour or description (<c>PATCH …/{id}</c>, POC-5).</summary>
  /// <exception cref="ScriniumApiException">The call failed, e.g. a name another entry has (409).</exception>
  Task<AdminListEntry> ChangeAdminListEntryAsync(MetadataListKind kind, Guid id, ListEntryChange change, CancellationToken ct = default);

  /// <summary>Archives a list entry: it leaves the pickers but stays on its documents (<c>POST …/{id}/archive</c>, POC-5).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<AdminListEntry> ArchiveAdminListEntryAsync(MetadataListKind kind, Guid id, CancellationToken ct = default);

  /// <summary>Restores an archived list entry (<c>POST …/{id}/restore</c>, POC-5).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<AdminListEntry> RestoreAdminListEntryAsync(MetadataListKind kind, Guid id, CancellationToken ct = default);

  /// <summary>Deletes an unused list entry (<c>DELETE …/{id}</c>, POC-5).</summary>
  /// <exception cref="ScriniumApiException">The call failed, e.g. the entry is in use (409).</exception>
  Task DeleteAdminListEntryAsync(MetadataListKind kind, Guid id, CancellationToken ct = default);

  /// <summary>Finds groups by name (<c>GET /api/principals?kinds=group</c>), for Access tag grants and delegation (POC-5b).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<PrincipalSummary>> SearchGroupsAsync(string query, int limit, CancellationToken ct = default);

  /// <summary>Gets every Access tag, archived ones included (<c>GET /api/admin/access-tags</c>, POC-5b; needs <c>access-tags.manage</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<IReadOnlyList<AdminAccessTag>> GetAdminAccessTagsAsync(CancellationToken ct = default);

  /// <summary>Creates an Access tag (<c>POST /api/admin/access-tags</c>, POC-5b).</summary>
  /// <exception cref="ScriniumApiException">The call failed, e.g. a name another tag has (409) or an invalid grant (400).</exception>
  Task<AdminAccessTag> CreateAccessTagAsync(AccessTagCreate tag, CancellationToken ct = default);

  /// <summary>Changes an Access tag's name, colour or description (<c>PATCH /api/admin/access-tags/{id}</c>, POC-5b).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<AdminAccessTag> ChangeAccessTagAsync(Guid id, ListEntryChange change, CancellationToken ct = default);

  /// <summary>Replaces an Access tag's grants (<c>PUT …/{id}/grants</c>, POC-5b); the documents carrying it follow in the background.</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<AdminAccessTag> ReplaceAccessTagGrantsAsync(Guid id, IReadOnlyList<AccessTagGrantChange> grants, CancellationToken ct = default);

  /// <summary>Replaces an Access tag's delegation (<c>PUT …/{id}/delegates</c>, POC-5b).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<AdminAccessTag> ReplaceAccessTagDelegatesAsync(Guid id, IReadOnlyList<Guid> addedBy, IReadOnlyList<Guid> removedBy, CancellationToken ct = default);

  /// <summary>Archives an Access tag (<c>POST …/{id}/archive</c>, POC-5b): it can't be added, but keeps granting where it is.</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<AdminAccessTag> ArchiveAccessTagAsync(Guid id, CancellationToken ct = default);

  /// <summary>Restores an archived Access tag (<c>POST …/{id}/restore</c>, POC-5b).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<AdminAccessTag> RestoreAccessTagAsync(Guid id, CancellationToken ct = default);

  /// <summary>Deletes an unused Access tag (<c>DELETE …/{id}</c>, POC-5b).</summary>
  /// <exception cref="ScriniumApiException">The call failed, e.g. the tag is in use (409).</exception>
  Task DeleteAccessTagAsync(Guid id, CancellationToken ct = default);

  /// <summary>How many documents carry an Access tag (<c>GET …/{id}/impact</c>, POC-5b), asked before a grant change is saved.</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<int> GetAccessTagImpactAsync(Guid id, CancellationToken ct = default);

  /// <summary>Gets the routing map (<c>GET /api/admin/access-tags/routing-map</c>, POC-5b).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<RoutingMap> GetRoutingMapAsync(CancellationToken ct = default);

  /// <summary>The System status page's snapshot (<c>GET /api/admin/health</c>, ADMIN-1; needs <c>system.health</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<HealthReport> GetHealthAsync(CancellationToken ct = default);

  /// <summary>The problem counts for the status bar's badge (<c>GET /api/admin/health/summary</c>, ADMIN-1).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<HealthSummary> GetHealthSummaryAsync(CancellationToken ct = default);

  /// <summary>The outbox consumers and the dead deliveries by reason (<c>GET /api/admin/outbox</c>, ADMIN-1).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<OutboxReport> GetOutboxAsync(CancellationToken ct = default);

  /// <summary>
  /// Retries the dead deliveries of one reason (<paramref name="group"/>), or all of them when it is <c>null</c>
  /// (<c>POST /api/admin/outbox/dead-letters/retry</c>, ADMIN-1; needs <c>system.maintain</c>).
  /// </summary>
  /// <returns>How many deliveries are tried again.</returns>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<int> RetryDeadLettersAsync(string? group, CancellationToken ct = default);

  /// <summary>
  /// Removes processes that aren't running from System status (<c>POST /api/admin/health/instances/remove</c>, ADMIN-7;
  /// needs <c>system.maintain</c>). Those still running are skipped.
  /// </summary>
  /// <returns>How many were removed.</returns>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<int> RemoveInstancesAsync(IReadOnlyList<string> instanceIds, CancellationToken ct = default);

  /// <summary>Uploads per day for the last <paramref name="days"/> days in <paramref name="timeZone"/>, an IANA id (<c>GET /api/admin/stats/uploads</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<UploadStats> GetUploadStatsAsync(int days, string timeZone, CancellationToken ct = default);

  /// <summary>Time per stage over the last <paramref name="days"/> days in <paramref name="timeZone"/> (<c>GET /api/admin/stats/stage-times</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<StageTimes> GetStageTimesAsync(int days, string timeZone, CancellationToken ct = default);

  /// <summary>The search index, its settings and rebuilds (<c>GET /api/admin/search-index</c>, ADMIN-1).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<SearchIndexReport> GetSearchIndexAsync(CancellationToken ct = default);

  /// <summary>The search cluster's health, nodes and shards (<c>GET /api/admin/search-cluster</c>, ADMIN-1).</summary>
  /// <exception cref="ScriniumApiException">The call failed.</exception>
  Task<SearchClusterReport> GetSearchClusterAsync(CancellationToken ct = default);

  /// <summary>Starts a rebuild into a new index (<c>POST /api/admin/search-index/rebuilds</c>, ADMIN-1; needs <c>system.maintain</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed, e.g. a rebuild is already running.</exception>
  Task<SearchIndexRebuild> StartSearchIndexRebuildAsync(int shards, int replicas, CancellationToken ct = default);

  /// <summary>Cancels a rebuild (<c>DELETE /api/admin/search-index/rebuilds/{id}</c>, ADMIN-1; needs <c>system.maintain</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed, e.g. it has already ended.</exception>
  Task<SearchIndexRebuild> CancelSearchIndexRebuildAsync(Guid rebuildId, CancellationToken ct = default);

  /// <summary>Changes the live index's replicas and refresh interval (<c>PUT /api/admin/search-index/settings</c>, ADMIN-1; needs <c>system.maintain</c>).</summary>
  /// <exception cref="ScriniumApiException">The call failed, e.g. a value out of range.</exception>
  Task<SearchIndexSettingsResult> ChangeSearchIndexSettingsAsync(int replicas, string refreshInterval, CancellationToken ct = default);
}