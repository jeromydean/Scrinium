# SEARCH-12: OpenSearch spike

**PLAN item:** new (to be added to `PLAN.md` once the SEARCH-9 session finishes; the user wants this next). **Status:** draft

Background, the feature-by-feature comparison and sources: [docs/OPENSEARCH_EVALUATION.md](../OPENSEARCH_EVALUATION.md).

**Decisions already made (don't revisit):**
- Why: managed hosting for customers who don't want to run search (for PHI: a provider that signs a BAA, today Amazon OpenSearch Service **domains**, not Serverless) and easier sharding, also self-hosted.
- **Approximate bundle counts are acceptable** for `total` and future facet counts (a `cardinality` aggregation on `bundle_id`). Exact counts are not a reason to stay on Solr.
- **Search syntax:** OpenSearch must offer about the same as SEARCH-9: `AND`/`OR`/`NOT` as uppercase words, `-word`, `"phrase"`, `word*`, parentheses, no field syntax, lenient with broken input. A small rewrite in Scrinium (e.g. `OR` → `|` for `simple_query_string`) is allowed; the exact rules for edge cases may differ if they are written down.
- It's a spike: Solr stays the engine the API and Worker use. Nothing is removed. The result is a go/no-go with evidence, not a migration.
- No new packages: OpenSearch's REST API through `HttpClient` and `System.Text.Json`, like the Solr code. Container tests start OpenSearch with the generic `ContainerBuilder` from the already-approved `Testcontainers` package (like `SolrFixture`).
- Writes route by bundle (`routing=<bundleId>`), and the index is created with `"dynamic": "strict"`.

## SEARCH-12a: correctness prototype

**Goal:** An OpenSearch implementation of `ISearchService` and `ISearchSchemaInitializer` passes the same behavior checks as the Solr one, so the remaining question is only speed.

**Done when:**
- `src/Scrinium.Infrastructure/Search/OpenSearch/` has `OpenSearchSearchService : ISearchService` and `OpenSearchIndexInitializer : ISearchSchemaInitializer`, built like `SolrSearchService` (mapping and query JSON built with `System.Text.Json`, no string-built JSON).
  - Search: the access filter, the eight API filters, one hit per bundle (`collapse` on `bundle_id`, best score, lowest position on a tie), the sort `score desc, bundle_id asc`, `total` from `cardinality` on `bundle_id` (`precision_threshold` 40,000), snippets with the `SearchSnippet` markers, the `doc_number` rule for a whole number.
  - Writes: `_bulk` with `routing`; **every item's status is checked** and a failed item throws, so `SearchIndexConsumer`'s one-at-a-time retry still works.
  - `ResetAsync` deletes and recreates the index from a fixed mapping (`english`, `standard` and a `text_filename` analyzer equal to `SolrSchema.FileNameType`).
- The search box text goes through a `simple_query_string` built in one place (like `SolrMainQuery`), with a small rewrite of `AND`/`OR`/`NOT` if needed. Unit tests cover the rewrite.
- Unit tests with a recording `HttpMessageHandler` (copy `SolrSearchServiceTests`), including a `_bulk` response with `"errors": true` that must throw.
- Container tests `OpenSearchSearchTests` and `OpenSearchIndexTests` (new `OpenSearchFixture`, own index per test class) cover the cases of `SolrSearchTests` that describe behavior: access, filters, one hit per bundle, snippets, stemming, the SEARCH-9 syntax cases. Each case whose result differs from Solr is listed in the notes below, with the reason.
- A container test measures how far `total` is off for a known number of bundles (e.g. 1,000, 50,000, 200,000) and the notes record it.
- `docker-compose.yml` gets an `opensearch` service behind a compose profile, so `up.ps1` doesn't start it by default. `docker/README.md` documents `vm.max_map_count` for the Podman machine and the dev-only security setting.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1`.

**Files:** `src/Scrinium.Infrastructure/Search/OpenSearch/` (new), `tests/Scrinium.Infrastructure.Tests/OpenSearch*Tests.cs`, `tests/Scrinium.Containers.Tests/OpenSearch*.cs` and `ContainerImages.cs`, `docker-compose.yml`, `docker/README.md`, `docker/container-tests.ps1` if the image must be pulled there. Copy `SolrSearchService`/`SolrSearchServiceTests` and `SolrFixture`/`SolrSearchTests`.

**Out of scope:** switching the API or Worker (`Program.cs`), the desktop, facets (SEARCH-4), SEC-2, removing or changing Solr code, the OpenAPI text.

## SEARCH-12b: speed at 10M sheets

**Goal:** The SEARCH-7 variant C request shape measured on OpenSearch at 10M sheets on this machine, next to Solr's numbers.

**Done when:**
- `Scrinium.SearchBenchmark` can load and query OpenSearch, with the same generated data and users as SEARCH-7: tokens on every sheet (D8), collapse, the seven search fields, 50 rows, distinct users and repeated users, the load profile. Same heap as the Solr run.
- `docs/benchmarks/SEARCH-12.md` has the results next to SEARCH-7 variant C, plus indexing speed and index size.
- The numbers for broad users' empty searches are compared with SEARCH-8's problem (0.3 to 1.5 s on Solr).
- **1 shard against 2 shards** (asked by the user 2026-12-21): the same data and requests run twice on one OpenSearch node, once with one primary shard (the like-for-like comparison with Solr's one core) and once with two, with bundles routed by `bundle_id`. The report shows both side by side, and the hit counts of every empty search match between the two runs. That checks that routing keeps collapse and `cardinality` right across shards.
- Definition of done in AGENTS.md passes.

**How to read 1 against 2 shards:** both shards share one machine's CPU, memory and disk, so this measures whether splitting a search across shards helps (OpenSearch searches a request's shards in parallel), not what a second machine would add. OpenSearch's concurrent segment search can already spread one shard's work over several threads (*verify* whether it is on by default in the pinned version), which would shrink the difference; the report records whether it was on. Two nodes on separate machines are the real scaling test and come later, if the spike says go.

**Out of scope:** tuning beyond heap, refresh interval and shard count; replicas; more than one node; SolrCloud with two shards (it needs ZooKeeper; add it only if 2 shards help OpenSearch a lot and the user wants the same comparison for Solr).

## After the spike

A recommendation in `docs/OPENSEARCH_EVALUATION.md` (go, no-go, or go with conditions). If go: the user decides, then the changed design records in `docs/ARCHITECTURE.md` ("Solr for search", D8's clause rule, D9's wording, the facet decision, SEARCH-9's syntax) and a migration item in `PLAN.md`, ordered before SEARCH-4 and SEARCH-8.

## Open questions for the user

1. **Access filter in 12a.** Today only bundle documents carry tokens, and SEC-2 (tokens on sheets) isn't built. Options:
   - (a) the prototype uses OpenSearch's parent/child `join` field, like today's join (no Core changes);
   - (b) do SEC-2's indexing half first, putting the bundle's tokens on each sheet, which helps Solr too;
   - (c) the prototype looks the tokens up itself.

   Recommended: (b) if SEC-2 comes soon anyway, otherwise (a). 12b measures the D8 shape either way.
2. Is 12b worth its cost (a few days of benchmark porting plus a ~17 GiB index, about twice the run time with the 2-shard run; the 2-shard index comes from loading the data again or from `_split` on the 1-shard index, which keeps routing and may be faster, *verify*), or does 12a plus a smaller run (1M sheets) decide it?
3. Opensearch image version to pin: the 3.6 LTS line, or the newest 3.x (3.10.1)? AWS domains trail upstream, so the LTS line may match what customers get.
