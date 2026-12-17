# SEARCH-1: Search API endpoint

**PLAN item:** Roadmap §2 "Security & search", SEARCH-1. **Status:** done (2026-12-17, see docs/HISTORY.md).

**Goal:** An authenticated user can call `GET /api/search` and get a page of the sheets their tokens may see whose bundle name matches the query. The response includes the total match count, plain GUID strings, and each hit's root sheet name.

**Findings that shaped this spec (checked live on 2026-12-17 against the dev core, Solr 10.1, `_default` configset):**
- The core has **no copy fields** (`/schema/copyfields` is empty), and `_text_` matches nothing (`_text_:*` gives 0 of 6 docs). The `_default` configset ships `<copyField source="*" dest="_text_"/>` commented out. So today's `SearchSheetsAsync` query on `_text_` can never match a word.
- `name` (`text_general`, indexed on roots only) is searchable, but the standard tokenizer keeps a `.` between two letters: `scrinium-e2e-<guid>.pdf` gives `<guid>` and `pdf` only when the guid ends in a digit; otherwise one word `<guid>.pdf`. Likewise `invoice.pdf` is one word, so `invoice` doesn't match it (follow-up SEARCH-2). The smoke test names its upload `scrinium-e2e-<guid>-smoke.pdf` so the guid is always a word.
- `/select` defaults to `rows=10`. The sort `score desc, root_id asc, sequence_number asc` works on the current schema.

**Decisions already made (don't revisit):**
- **Searchable text = the root's `name` field.** Query `name`, not `_text_`. Don't add copy fields or change `SolrSchema`. Only roots have a name today, so a word query returns root sheets only; the user accepted this until more searchable fields exist. When OCR (ING-3) adds a text field, the query will cover that field too (a later task).
- **Blank `q`** (missing or whitespace) matches all visible sheets, roots and children (`*:*` from `SolrQuery.BuildFieldQuery`). Words are ANDed and escaped (existing behavior); no wildcards, no prefix matching.
- **Access:** `RequireAuthorization()`; tokens from `AccessTokens.FromClaims(context.User)`; **403** Problem (same text as upload) when there are none, without calling `ISearchService`. The root-join filter in `SolrSearchService` stays the only access check (fail closed: no tokens → no Solr call, empty result).
- **Paging: `offset` / `limit`**, chosen for load-more-as-you-scroll clients with a virtualized list. A virtual list asks for "items N..N+M" as rows come into view, and `total` sizes the scrollbar. This maps directly onto offset/limit (e.g. Blazor `Virtualize`'s `ItemsProvider` passes `StartIndex`/`Count` and needs `TotalItemCount`). Jumping by dragging the scrollbar is a plain `offset`. Defaults: `offset` 0 (0..10000), `limit` 20 (1..100). Out of range, non-numeric, or `q` over 500 characters → **400**. Not cursor paging (Solr `cursorMark`): it can't jump to an arbitrary position.
- **Stable order:** `sort=score desc,root_id asc,sequence_number asc`, so pages don't overlap when scores tie.
- **Every hit carries `rootName`, the name of its root sheet** (the bundle's name). For a root hit, that's its own `name`. For a child hit, `SolrSearchService` fills it with **one** extra Solr query per page: `id:("<root1>" OR "<root2>" ...)` with `fl=id,name`, over the distinct root ids of the page's child hits. That query needs no access filter, because a child is visible only if its root is. `rootName` is `null` only if the root isn't in the index.
- **Response shape:** plain GUID strings, camelCase, via API DTOs (the domain `Identity` stays as is; the upload response's `{"value": ...}` is out of scope):
  ```json
  { "total": 1, "offset": 0, "limit": 20,
    "hits": [ { "sheetId": "<guid>", "rootId": "<guid>", "sequenceNumber": 0, "rootName": "scrinium-e2e-....pdf" } ] }
  ```
- **Solr errors** are not caught: `HttpRequestException` propagates and the API returns 500 (logged by ASP.NET Core). No 503 mapping in this task.

**Done when:**
- `ISearchService.SearchSheetsAsync(string query, IEnumerable<string> tokens, int offset, int limit, CancellationToken ct = default)` returns `Task<SheetSearchResult>`. It throws `ArgumentOutOfRangeException` for `offset < 0` or `limit < 1`.
- New `src/Scrinium.Core/Models/SheetSearchResult.cs`: `sealed record SheetSearchResult(long Total, IReadOnlyList<SheetSearchHit> Hits)` with a static `Empty`.
- `SheetSearchHit` gets `string? RootName`.
- `SolrSearchService` queries `name` and sends `start`, `rows` and the sort above. It reads `response.numFound` into `Total` and fills `RootName` as described (no second query when the page has no child hits). No tokens → `SheetSearchResult.Empty` without calling Solr. `SolrQuery.BuildSelectUrl` takes the extra parameters (start, rows, sort, field list), still URL-encoded with `Uri.EscapeDataString`; root ids in the lookup query go through `SolrQuery.Quote`.
- New `src/Scrinium.API/Endpoints/SearchEndpoints.cs` (`MapSearchEndpoints`, `GET /api/search`), plus `SearchResponse.cs` and `SearchHitResponse.cs` (records with `Guid` ids), mapped in `Program.cs`.
- Tests in `tests/Scrinium.API.Tests/SearchEndpointTests.cs` (factory gets a `Mock<ISearchService> Search`, registered like `Storage`):
  - `Search_NoToken_Returns401`
  - `Search_ValidTokenWithoutIdRoleOrDepartmentClaims_Returns403AndDoesNotSearch`
  - `Search_DevUserToken_PassesClaimTokensQueryAndPaging` (the five dev-user tokens, `q`, `offset`, `limit` reach the mock)
  - `Search_NoPagingParameters_UsesOffset0Limit20`
  - `Search_Hits_ReturnsTotalRootNameAndPlainGuidStrings` (asserts `sheetId` is a JSON string, not an object)
  - `Search_InvalidParameters_Returns400` (theory: `offset=-1`, `offset=10001`, `limit=0`, `limit=101`, `limit=abc`, a 501-character `q`)
- `SolrSearchServiceTests` updated and extended:
  - The query uses `name` (not `_text_`) and sends `start`/`rows`/`sort`.
  - It parses `numFound`.
  - A root hit gets its own name with no second request.
  - Child hits get their root's name from one lookup request for the distinct root ids.
  - No tokens returns empty without calling Solr; an invalid offset or limit throws.
  - `SolrQueryTests` covers the new `BuildSelectUrl` parameters.
- **Live check:** `docker/e2e-smoke.ps1` calls `GET /api/search?q=<runId>` as the dev user after indexing. It checks that `total` is 1, that `hits[0].sheetId` equals the uploaded bundle id with `sequenceNumber` 0, and that `rootName` equals the uploaded file name. The script passes against the running stack.
- Definition of done in AGENTS.md passes (format, build, test, verify format).

**Files:** `src/Scrinium.Core/Interfaces/ISearchService.cs`, `src/Scrinium.Core/Models/SheetSearchHit.cs`, `SheetSearchResult.cs` (new); `src/Scrinium.Infrastructure/Search/Solr/SolrSearchService.cs`, `SolrQuery.cs`; `src/Scrinium.API/Endpoints/SearchEndpoints.cs`, `SearchResponse.cs`, `SearchHitResponse.cs` (new), `src/Scrinium.API/Program.cs`; `tests/Scrinium.API.Tests/ScriniumApiFactory.cs`, `SearchEndpointTests.cs` (new); `tests/Scrinium.Infrastructure.Tests/SolrSearchServiceTests.cs`, `SolrQueryTests.cs`; `docker/e2e-smoke.ps1`. Copy the endpoint shape of `DocumentEndpoints.cs` and the test shape of `DocumentUploadAuthenticationTests.cs`.

**Out of scope:** Solr schema and copy fields; full text or OCR; returning a bundle's children when its name matches; names on child sheets (a domain-model change: today only roots have a `Name` and `Demote` clears it); the `Identity` JSON shape elsewhere (upload response); bundle browsing (API-1); 503 mapping; facets, highlighting, cursor paging; client code; new packages.