using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Identity-aware search projection. Each sheet has a document with its own fields, its file's and its bundle's, and each
/// bundle an entry with the fields and page texts of all its sheets (SEARCH-24). Both carry the bundle's ACL tokens, and every
/// search keeps only documents that grant one of the caller's tokens. Searches and facets run on the entries, so words may be on
/// different pages, and return one hit per bundle.
/// </summary>
public interface ISearchService
{
  /// <summary>
  /// Searches the bundles visible to any of <paramref name="tokens"/> and returns one page of hits (one
  /// per bundle, its best-matching sheet) plus the total number of matching bundles. No tokens returns
  /// <see cref="SheetSearchResult.Empty"/>.
  /// </summary>
  /// <param name="request">The words, page and filters.</param>
  /// <param name="tokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the search.</param>
  /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="tokens"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">The request's offset is negative or its limit is below 1.</exception>
  Task<SheetSearchResult> SearchSheetsAsync(SheetSearchRequest request, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>
  /// Returns the bundles visible to any of <paramref name="tokens"/> whose page text is most like the given sheets'
  /// (SEARCH-19), best first, one hit per bundle, never the request's own bundle. Hits have no snippet and no matching
  /// pages; <see cref="SheetSearchResult.Total"/> is the number of hits. No tokens returns
  /// <see cref="SheetSearchResult.Empty"/>.
  /// </summary>
  /// <param name="request">The bundle, its sheets to compare and how many bundles to return.</param>
  /// <param name="tokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the search.</param>
  /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="tokens"/> is null.</exception>
  /// <exception cref="ArgumentException">The request names no sheet.</exception>
  /// <exception cref="ArgumentOutOfRangeException">The request's limit is below 1.</exception>
  Task<SheetSearchResult> FindSimilarAsync(SimilarSearchRequest request, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>
  /// Counts, for the bundles visible to any of <paramref name="tokens"/> and matching the request's words, how many
  /// each facet option would match (POC-6, SEARCH-4): each facet with every filter except its own. No tokens returns
  /// <see cref="SheetFacetResult.Empty"/> without asking the index (fail closed).
  /// </summary>
  /// <param name="request">The words, filters, time zone, histogram span and limits.</param>
  /// <param name="tokens">The caller's access tokens.</param>
  /// <param name="ct">Cancels the request.</param>
  /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="tokens"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException">A limit is below 1.</exception>
  Task<SheetFacetResult> GetFacetsAsync(SheetFacetRequest request, IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>
  /// Tells which status, assignee and date values any bundle visible to any of <paramref name="tokens"/> has (WORK-1). It runs
  /// inside the access filter, so it reveals nothing about other bundles. No tokens returns <see cref="UsedFilters.None"/>.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is null.</exception>
  Task<UsedFilters> GetUsedFiltersAsync(IEnumerable<string> tokens, CancellationToken ct = default);

  /// <summary>
  /// Writes one batch to the index: indexes its sheets and bundle entries and deletes its sheet documents and bundle
  /// entries. The changes become searchable within about a second, without an explicit commit. Sends
  /// nothing when the batch is empty.
  /// </summary>
  /// <param name="batch">The batch; no document may be both indexed and deleted.</param>
  /// <param name="ct">Cancels the update.</param>
  /// <exception cref="ArgumentNullException"><paramref name="batch"/> is null.</exception>
  /// <exception cref="ArgumentException">A document is both indexed and deleted.</exception>
  /// <exception cref="SearchUnavailableException">The index is unreachable, too slow or overloaded; the batch may be partly written.</exception>
  /// <exception cref="HttpRequestException">The index rejected the update.</exception>
  Task UpdateAsync(SearchIndexBatch batch, CancellationToken ct = default);

  /// <summary>
  /// Writes one batch to the indexes in <paramref name="targets"/> (ADMIN-1): the live index through the alias,
  /// a rebuild's target, or both. A failed item on either fails the update.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="batch"/> or <paramref name="targets"/> is null.</exception>
  /// <exception cref="ArgumentException">A document is both indexed and deleted.</exception>
  /// <exception cref="SearchUnavailableException">An index is unreachable, too slow or overloaded; the batch may be partly written.</exception>
  /// <exception cref="HttpRequestException">An index rejected the update.</exception>
  Task UpdateAsync(SearchIndexBatch batch, IndexTargets targets, CancellationToken ct = default);

  /// <summary>
  /// Asks for a sign of life (ISSUE-21): whether the indexes in <paramref name="targets"/> answer and can take writes. After
  /// an update timed out, it tells an outage from an update that is itself the problem. Never throws for an outage.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="targets"/> is null.</exception>
  Task<bool> IsAvailableAsync(IndexTargets targets, CancellationToken ct = default);
}