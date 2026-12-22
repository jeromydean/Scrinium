# SEARCH-14: Replace Solr with OpenSearch

**PLAN item:** SEARCH-14 (section 1). **Status:** ready (the user, 2026-12-21: decision "go" on SEARCH-13; this spec is followed without a separate review, the user reviews spec and code together at the end)

Background: [docs/OPENSEARCH_EVALUATION.md](../OPENSEARCH_EVALUATION.md) "Recommendation"; prototype from [SEARCH-12](SEARCH-12.md).

**Decisions already made (don't revisit):**
- **Go** (SEARCH-13, the user 2026-12-21). One engine: Solr is removed from code, tests, dev stack, scripts and current docs. Historical records (`docs/HISTORY.md`, `docs/benchmarks/`, finished specs in `docs/tasks/`, `docs/ARCHITECTURE_REVIEW.md`) stay as written; a short note points at the switch where a reader could be misled.
- **OpenSearch 3.10.1 only.** Testing against the oldest allowed version is a follow-up item, not part of this task.
- **The 10M benchmark run is deferred** to a follow-up item. The benchmark must still work on OpenSearch (its container test passes).
- **SEC-2 is finished as part of the switch** (OpenSearch has no join):
  - search filters on each sheet's `access_tokens` (the prototype already does);
  - **there is no bundle document any more**: nothing searches it. `BundleIndexed` now means "re-index this bundle's sheets" (that is the "re-index the bundle" message: an ACL change, a new document number or a merge sends it), and a bundle that no longer exists has all its sheets deleted from the index (`_delete_by_query` on `bundle_id`, routed by bundle). This also covers RET-1's condition (a bundle's sheets leave the index with it).
  - `allowed_access_tokens`, `created_at` and `doc_type` leave the mapping; `SearchIndexBatch.Bundles` goes away and `BundleDeletes` means "delete every sheet of these bundles".
- No new packages: the REST API through `HttpClient` and `System.Text.Json`. Configuration `Search:OpenSearch:BaseUrl` (the node, e.g. `http://localhost:9200/`) and `Search:OpenSearch:Index` (`scrinium`), bound to `OpenSearchOptions` (`IOptions<T>`), with `Shards` (1) and `Replicas` (0).
- Dev stack: the `opensearch` service starts by default (no profile), security plugin off (dev only, as now). Authentication to a real cluster (basic auth, or SigV4 for Amazon OpenSearch Service) is a follow-up item.
- Breaking changes allowed: the dev stack is reset (`down.ps1 -Volumes`, `up.ps1`); the user agreed to delete the Solr containers and volumes (`scrinium-solr`, `scrinium-bench-solr`).
- Field names stay (`page_text`, `bundle_id`, …) and sheet ids stay `bundleId!sheetId` (a sheet that moves gets a new document under its new bundle's routing; the old one is deleted by id).

**Goal:** The API, Worker, document generator and dev scripts index and search with OpenSearch; every search behavior that worked on Solr works on OpenSearch (or differs as written down in the evaluation); no Solr code, tests, container or config is left.

**Done when:**
- `src/Scrinium.Infrastructure/Search/Solr/` is gone. Everything the OpenSearch code borrowed from it lives under `Search/OpenSearch/` with OpenSearch names (`OpenSearchFields`, `OpenSearchSheetDocument`, `OpenSearchDocumentIds`), except `SearchSnippet`, which moves to `Search/`. `OpenSearchMapping.Fields` lists the OpenSearch types directly (no Solr type translation).
- The API (`ISearchService`) and Worker (`ISearchService`, `ISearchSchemaInitializer`) use `OpenSearchSearchService` and `OpenSearchIndexInitializer`; the document generator too. `appsettings.json` and `ScriniumApiFactory` use `Search:OpenSearch`.
- `SearchIndexConsumer`: a `BundleIndexed` message re-indexes every current sheet of the bundle (loaded with `ISheetRepository.GetByBundleAsync`, locked like the others, sheets already in the batch not repeated); a bundle that doesn't exist becomes a bundle delete. Tests in `SearchIndexConsumerTests`: sheets of an indexed bundle are written with the bundle's current tokens; a missing bundle produces a bundle delete; a sheet in both the batch and the bundle is written once.
- `OpenSearchSearchService.UpdateAsync`: the bulk, then for bundle deletes a refresh and one `_delete_by_query` (routing = bundle id, `conflicts=proceed`) per bundle; a failure throws. Unit tests with the recording handler; container tests: after a bundle delete its sheets are not found; after its sheets are re-indexed with other tokens, the old token finds none of them and the new token finds all of them (SEC-2's container test).
- Container tests: `Solr*` tests and `SolrFixture`/`SolrTestCore` are gone, the OpenSearch ones pass, `ContainerImages` and `container-tests.ps1` no longer pull Solr. The benchmark runs only on OpenSearch (Solr engine, `Solr/` folder and Solr-only ACL variants removed), and its container test passes.
- `docker-compose.yml`, `up.ps1`, `container-tests.ps1`, `search-benchmark.ps1` and `e2e-smoke.ps1` have no Solr; `e2e-smoke.ps1` checks the access filter on OpenSearch.
- The API contract (`SearchEndpoints` OpenAPI text) describes the search syntax in Scrinium's own terms, not as edismax or `simple_query_string`, including the stop-word rule.
- Current docs say OpenSearch: `README.md`, `AGENTS.md`, `INGESTION.md`, `docs/ARCHITECTURE.md` (glossary, decisions), `docker/README.md`, `docs/OPENSEARCH_EVALUATION.md` (decision recorded), code comments.
- UI live check passes against the reset dev stack, screenshots looked at.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1`.
- `PLAN.md`: SEARCH-13 and SEARCH-14 (and SEC-2) move to `docs/HISTORY.md`; new items for the oldest-version test, the 10M run, cluster authentication; SEARCH-4, SEARCH-8, SEARCH-11, ARCH-4 and RET-1 reworded for OpenSearch.

**Files:** `src/Scrinium.Infrastructure/Search/`, `src/Scrinium.Core/Models/SearchIndexBatch.cs`, `src/Scrinium.Worker/`, `src/Scrinium.API/`, `src/Scrinium.DocumentGenerator/`, `src/Scrinium.SearchBenchmark/`, matching tests, `docker/`, `docker-compose.yml`, docs above.

**Out of scope:** SEC-1 (permission levels; it will send `BundleIndexed` on an ACL change), facets (SEARCH-4), the landing-page cost (SEARCH-8), an application cache, cluster authentication, a second OpenSearch version, the 10M run.