# SEARCH-12: OpenSearch spike

**PLAN item:** SEARCH-12 (section 1; the user's pick for the next task). **Status:** ready (open questions answered by the user 2026-12-22)

Background, the feature-by-feature comparison and sources: [docs/OPENSEARCH_EVALUATION.md](../OPENSEARCH_EVALUATION.md).

**Decisions already made (don't revisit):**
- Why: managed hosting for customers who don't want to run search (for PHI: a provider that signs a BAA, today Amazon OpenSearch Service **domains**, not Serverless) and easier sharding, also self-hosted.
- **Approximate bundle counts are acceptable** for `total` and future facet counts (a `cardinality` aggregation on `bundle_id`). Exact counts are not a reason to stay on Solr.
- **Search syntax:** OpenSearch must offer about the same as SEARCH-9: `AND`/`OR`/`NOT` as uppercase words, `-word`, `"phrase"`, `word*`, parentheses, no field syntax, lenient with broken input. A small rewrite in Scrinium (e.g. `OR` → `|` for `simple_query_string`) is allowed; the exact rules for edge cases may differ if they are written down.
- It's a spike: Solr stays the engine the API and Worker search with. Nothing is removed. The result is a go/no-go with evidence, not a migration.
- **Access filter: tokens on every sheet (D8), by building SEC-2's indexing half first** (step 0 below), not with OpenSearch's parent/child join.
- **OpenSearch version: the newest release, 3.10.1** (`opensearchproject/opensearch:3.10.1`; check the tag exists when pulling, and if a newer 3.10.x patch is out, use it and note it).
- **Benchmark at 1M sheets, one shard.** No 10M run and no 1-shard-against-2-shards test (the user, 2026-12-22).
- No new packages: OpenSearch's REST API through `HttpClient` and `System.Text.Json`, like the Solr code. Container tests start OpenSearch with the generic `ContainerBuilder` from the already-approved `Testcontainers` package (like `SolrFixture`).
- Writes route by bundle (`routing=<bundleId>`), and the index is created with `"dynamic": "strict"`.

## Step 0: tokens on sheet documents (SEC-2's indexing half)

**Goal:** Every sheet document carries its bundle's access tokens, in both engines, so the prototype can filter sheets directly. Solr's search doesn't change yet.

**Done when:**
- `SheetIndexEntry` carries the bundle's tokens (`Bundle.AllowedAccessTokens`); `SearchIndexConsumer` fills them from the bundle it already loads for the document number.
- `SolrSheetDocument` writes them to a **new** field `access_tokens` (multi-valued `string`, added to `SolrSchema.RequiredFields`).
- **Security rule: never write sheet tokens to `allowed_access_tokens`.** Solr's join filter matches `allowed_access_tokens` on any document and then admits the whole bundle, so a stale sheet token (see below) would keep a revoked user's access. Only bundle documents hold `allowed_access_tokens` until SEC-2 switches the filter. A test covers this: a sheet document has `access_tokens` and no `allowed_access_tokens`.
- Unit tests: `SolrSheetDocumentTests` (field written, empty token list), `SearchIndexConsumerTests` (tokens come from the sheet's current bundle).
- `docs/ARCHITECTURE.md` glossary gets `access_tokens`.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1` (Solr schema change).

**Known gap, left to SEC-2:** an ACL change re-indexes only the bundle document, so sheets keep their old `access_tokens` until they are indexed again. Harmless for Solr (its search still uses the join). The OpenSearch prototype filters on sheet tokens, so it shares the gap; the notes say so. SEC-2 adds the "re-index the bundle's sheets" message and switches Solr's filter.

**Out of scope:** switching Solr's access filter, the ACL-change re-index, SEC-1's Read-only tokens.

## SEARCH-12a: correctness prototype

**Goal:** An OpenSearch implementation of `ISearchService` and `ISearchSchemaInitializer` passes the same behavior checks as the Solr one, so the remaining question is only speed.

**Done when:**
- `src/Scrinium.Infrastructure/Search/OpenSearch/` has `OpenSearchSearchService : ISearchService` and `OpenSearchIndexInitializer : ISearchSchemaInitializer`, built like `SolrSearchService` (mapping and query JSON built with `System.Text.Json`, no string-built JSON).
  - Search: the access filter as a `terms` filter on the sheets' `access_tokens` (no tokens: empty result, fail closed), the eight API filters, one hit per bundle (`collapse` on `bundle_id`, best score, lowest position on a tie), the sort `score desc, bundle_id asc`, `total` from `cardinality` on `bundle_id` (`precision_threshold` 40,000), snippets with the `SearchSnippet` markers, the `doc_number` rule for a whole number.
  - Writes: `_bulk` with `routing`; **every item's status is checked** and a failed item throws, so `SearchIndexConsumer`'s one-at-a-time retry still works. Bundle documents are written too (the interface sends them), though search doesn't need them.
  - `ResetAsync` deletes and recreates the index from a fixed mapping (`english`, `standard` and a `text_filename` analyzer equal to `SolrSchema.FileNameType`).
- The search box text goes through a `simple_query_string` built in one place (like `SolrMainQuery`), with a small rewrite of `AND`/`OR`/`NOT` if needed. Unit tests cover the rewrite.
- Unit tests with a recording `HttpMessageHandler` (copy `SolrSearchServiceTests`), including a `_bulk` response with `"errors": true` that must throw.
- Container tests `OpenSearchSearchTests` and `OpenSearchIndexTests` (new `OpenSearchFixture`, own index per test class) cover the cases of `SolrSearchTests` that describe behavior: access, filters, one hit per bundle, snippets, stemming, the SEARCH-9 syntax cases. Each case whose result differs from Solr is listed in the notes below, with the reason.
- A container test measures how far `total` is off for a known number of bundles (e.g. 1,000, 50,000, 200,000) and the notes record it.
- `docker-compose.yml` gets an `opensearch` service behind a compose profile, so `up.ps1` doesn't start it by default. `docker/README.md` documents `vm.max_map_count` for the Podman machine and the dev-only security setting.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1`.

**Files:** `src/Scrinium.Infrastructure/Search/OpenSearch/` (new), `tests/Scrinium.Infrastructure.Tests/OpenSearch*Tests.cs`, `tests/Scrinium.Containers.Tests/OpenSearch*.cs` and `ContainerImages.cs`, `docker-compose.yml`, `docker/README.md`, `docker/container-tests.ps1` if the image must be pulled there. Copy `SolrSearchService`/`SolrSearchServiceTests` and `SolrFixture`/`SolrSearchTests`.

**Out of scope:** switching the API or Worker (`Program.cs`), the desktop, facets (SEARCH-4), the rest of SEC-2, removing or changing Solr search code, the OpenAPI text.

## SEARCH-12b: speed at 1M sheets

**Goal:** The SEARCH-7 variant C request shape measured on OpenSearch and on Solr at 1M sheets on this machine, side by side.

**Done when:**
- `Scrinium.SearchBenchmark` can load and query OpenSearch, with the same generator, seed and users as SEARCH-7 scaled to 1M sheets (`-Sheets 1000000`): tokens on every sheet (D8), collapse, the seven search fields, 50 rows, distinct users and repeated users, the load profile. One node, one primary shard, no replicas.
- **Solr is measured again at 1M** with the same seed (variant C only), because SEARCH-7's numbers are for 10M. Same heap for both engines; each engine runs alone on the machine, with the other's container stopped.
- `docs/benchmarks/SEARCH-12.md` has both engines side by side, plus indexing speed and index size, and the machine and settings (including whether OpenSearch's concurrent segment search was on).
- The hit counts of every empty search match the generator's count of visible bundles in Solr and come within the measured `cardinality` error in OpenSearch.
- Definition of done in AGENTS.md passes.

**How to read it:** at 1M sheets both engines are fast, so differences in milliseconds matter less than how each grows from narrow to broad users. Broad users' empty searches (SEARCH-8) are the case to watch. A 10M run comes later, only if the spike says go.

**Out of scope:** 10M sheets; more than one shard or node (the user dropped the sharding test); replicas; tuning beyond heap and refresh interval.

## After the spike

A recommendation in `docs/OPENSEARCH_EVALUATION.md` (go, no-go, or go with conditions). If go: the user decides, then the changed design records in `docs/ARCHITECTURE.md` ("Solr for search", D8's clause rule, D9's wording, the facet decision, SEARCH-9's syntax) and a migration item in `PLAN.md`, ordered before SEARCH-4 and SEARCH-8.
