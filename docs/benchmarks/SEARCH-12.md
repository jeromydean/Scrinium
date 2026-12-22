# SEARCH-12b: Solr and OpenSearch side by side at 1M sheets

Both engines ran the SEARCH-7 variant C benchmark (tokens on every sheet) on the same data. The full generated reports are [SEARCH-12-solr.md](SEARCH-12-solr.md) and [SEARCH-12-opensearch.md](SEARCH-12-opensearch.md). This page puts their numbers next to each other and says what they mean for Scrinium. Times are milliseconds. "QTime" is Solr's `QTime` and OpenSearch's `took`; the round trip is measured by the client.

## Machine and settings

| | Solr | OpenSearch |
|---|---|---|
| Version | 10.1.0, standalone, one core, `_default` configset | 3.10.1, single node, one primary shard, no replicas, security plugin off |
| Heap | 2 GiB | 2 GiB |
| Concurrent segment search | (not applicable) | `enabled=false`, `mode=auto` (the 3.x default; not turned on for this run) |
| Request | `doc_type:sheet`, `{!terms f=access_tokens}`, collapse on `bundle_id`, edismax over seven fields, 50 rows, no highlighting | `term doc_type`, `terms access_tokens`, `collapse` on `bundle_id`, `simple_query_string` over seven fields, sort `_score, bundle_id, position`, 50 rows, `cardinality` count (`precision_threshold` 40,000), no highlighting |
| Cache reset per variant | core reload | `_cache/clear` |

Both ran in Podman on the same host: Windows 11 (10.0.26300), 32 logical processors, 15.5 GiB in the Podman machine. Each engine ran alone. The other engine's bench container was stopped. The dev stack containers (PostgreSQL, Solr, SeaweedFS, Keycloak) were running but idle. Seed 7: 1,000,000 sheets in 100,666 bundles, 200 containers, 5,000 users, 5.04% of bundles with their own tokens. The query words and users were identical on both engines.

## Indexing and size

| | Solr | OpenSearch |
|---|---:|---:|
| Generation (1,100,866 documents) | 28 s (34,739 sheets/s) | 25 s (39,731 sheets/s) |
| Index on disk | 1.4 GiB, 20 segments | 2.2 GiB, 22 segments |
| Heap in use after the queries (garbage included) | 1.3 GiB | 0.6 GiB |

OpenSearch's index is about 57% larger, most likely because it keeps the whole `_source` of every document; this wasn't broken down further. Indexing speed is about the same. Both used one bulk writer, and OpenSearch had refresh turned off during the load.

## Distinct users (every ACL filter new to the cache), QTime p50 / p95

| Query | Profile | Solr | OpenSearch |
|---|---|---:|---:|
| Empty search | narrow (≤ 0.5%) | **4 / 6** | 7 / 10 |
| Empty search | medium (~5%) | **6 / 8** | 7 / 10 |
| Empty search | broad (~50%) | 27 / 33 | **14 / 20** |
| Empty search | everything | 45 / 49 | **17 / 20** |
| Common word | narrow | **3 / 6** | 4 / 5 |
| Common word | medium | 5 / 7 | 5 / 7 |
| Common word | broad | 9 / 12 | **7 / 8** |
| Common word | everything | 11 / 13 | **8 / 9** |
| Rare word | all profiles | 1–4 / 1–5 | 1–3 / 2–4 |
| Two words (AND) | all profiles | 1–5 / 1–6 | 1–3 / 2–5 |
| Empty search with facet | narrow | **3 / 4** | 6 / 7 |
| Empty search with facet | medium | 7 / 12 | 8 / 10 |
| Empty search with facet | broad | 47 / 56 | **25 / 28** |
| Empty search with facet | everything | 68 / 78 | **35 / 38** |

Round trips add 1 to 3 ms on both.

## Same user (caches warm), QTime p50

| Query | Profile | Solr | OpenSearch |
|---|---|---:|---:|
| Empty search | narrow to everything | **0** (query result cache) | 3 / 6 / 13 / 16 |
| Common word | narrow to everything | 0 / 1 / 1 / 7 | 2 / 5 / 6 / 7 |
| Empty search with facet | narrow to everything | 1 / 8 / 39 / 62 | 5 / 10 / 26 / 32 |

Solr answers a repeated empty search from its query result cache. OpenSearch's request cache doesn't help here: it caches only `size: 0` requests, and Scrinium's search asks for 50 rows. Paging back and forth and refreshing the list are therefore cheap on Solr and full-price on OpenSearch.

## Load (8 clients, distinct users, the five query kinds in turn)

| Profile | Solr req/s | OpenSearch req/s | Solr round trip p95 | OpenSearch round trip p95 |
|---|---:|---:|---:|---:|
| narrow | **2,603** | 1,276 | **4.5** | 12 |
| medium | **1,292** | 773 | **12** | 20 |
| broad | 325 | **341** | 66 | **58** |
| everything | 211 | **246** | 98 | **84** |

## Cost of an ACL change (re-indexing the sheets)

| Change | Solr | OpenSearch |
|---|---:|---:|
| Median container (1,472 sheets) | 1.0 s | 0.3 s |
| Largest container (161,104 sheets) | **5.9 s** | 7.6 s |
| Median bundle override (6 sheets) | 0.1 s | 0.0 s |
| Largest bundle override (378 sheets) | 0.2 s | 0.2 s |

Both are well within what an ACL change can take (seconds, done by the Worker in the background).

## Correctness

- Solr: all 107,132 hit counts were exact.
- OpenSearch: all 64,035 hit counts were within 1% of the true number of visible bundles. The furthest was 0.247% off (for example 100,754 shown instead of 100,666 for "everything"). That is the `cardinality` estimate. Above `precision_threshold` (40,000 here; the maximum) it is approximate. The 12a container tests measured −0.52% to +0.06% at 200,000 bundles. The page of results itself is always exact; only the "N documents" count is estimated.
- On a small generated world, the visible bundle ids matched the generator exactly on both engines (container tests `SearchBenchmarkOpenSearchTests` and the Solr benchmark container tests).

## Reading

- **Neither engine is slow at 1M sheets.** Every p95 on a distinct user is under 80 ms, and most are under 15 ms. Variant C works on both.
- **Narrow and medium users, the common case, are faster on Solr.** Their empty searches and facets take about half the time. Under load Solr serves about twice as many requests per second, with a third of the p95. Most real users see a few percent of the archive, so this is the profile that matters most.
- **Broad and everything users are faster on OpenSearch.** Their empty search takes 14–17 ms instead of 27–45 ms, and their facet 25–35 ms instead of 47–68 ms. Under load OpenSearch is 5–15% ahead. Solr's collapse plus exact counting costs more as the visible set grows; OpenSearch's collapse with an estimated count costs less.
- **Repeats are free on Solr only.** Its query result cache answers the same user's empty search in 0 ms. OpenSearch recomputes it.
- **OpenSearch uses more disk (+57%) and less heap.**
- The difference is not large enough on either side to decide the question by itself. The decision rests on operations, features and the differences found in 12a. See the recommendation in [OPENSEARCH_EVALUATION.md](../OPENSEARCH_EVALUATION.md).

## Caveats

- One run each, one machine, one shard, with the dev stack idle alongside. Differences under about 20% are within run-to-run noise.
- OpenSearch's concurrent segment search was off (the default). It would use more cores per request, which helps the broad profiles when idle and hurts throughput under load. It wasn't measured.
- The 1M Solr run replaced the 10M SEARCH-7 index in the `scrinium-bench-solr` volume. Run `-Phase generate` at 10M before the next 10M measurement.