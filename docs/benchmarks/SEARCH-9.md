# SEARCH-9: edismax before and after

Run 2026-12-22 (UTC) with `docker/search-benchmark.ps1` on the 10M bench index (container `scrinium-bench-solr`, Solr 10.1.0, one core, heap 4 GiB), ACL variant C (tokens on every sheet, the variant SEC-2 will build). **Before:** the benchmark tool built from commit `a791978` (the whole query escaped and searched within one field at a time, `SolrQuery.BuildFieldsQueryWithNumber`). **After:** the tool at SEARCH-9 (`SolrMainQuery`: `defType=edismax`, `qf` = the seven search fields, `uf=-*`, `q.op=AND`, `lowercaseOperators=false`, `tie=0.1`). Everything else in the request is the same: `doc_type:sheet`, the ACL filter, the collapse to one hit per bundle, 50 rows, no highlighting.

## Result

**No slowdown.** Every median of the one-word and two-word queries is within ±7% of before, inside the run-to-run noise. The empty search, whose request is the same in both versions (`q=*:*`, standard parser), moves by up to 6% too; that is the noise level. The spec's threshold (more than 20% slower at the median) is not reached anywhere. Hit counts are identical in all four runs for every query.

## How it was measured

- Host: Windows, 32 logical processors; Solr in the Podman WSL machine (15.5 GiB, 32 processors).
- Data: the default shape, seed 7: 10,000,000 sheets in 1,001,350 bundles, 11,001,551 documents, 13.3–14.4 GiB on disk, 26–34 segments.
- Four runs in turn: before, after, before, after. Each one on a **freshly generated index** (`-Phase generate`, about 4 min), then `-Phase run -NoBuild -- --variants C --load-seconds 0 --report <file>`. Each run: 40 requests per data point from distinct users (every ACL filter new to the cache), 10 warm-up requests per query kind, the core reloaded first so Solr's caches start empty.
- **Why a fresh index per run:** each run ends by measuring ACL changes, which re-index up to 1.6M sheets. Four runs back to back on one index left 3.6M deleted documents and another segment layout each time, and every query, the unchanged empty search included, got 20–30% slower from run to run. Those runs were thrown away. A benchmark of query changes should not run twice on the same index without regenerating it.
- The generated words are only in `page_text`; file names are `Synthetic_Document_<n>`, and author and title are empty. So the change from "the whole query within one field" to "each word in any field" doesn't change any hit count here. On real data, a two-word query whose words are in different fields can find more than before.

## Median and p95 QTime, milliseconds (distinct users)

Each cell lists the two runs. "Change" compares the mean of the two medians. Medians of 1–3 ms are rounded to whole milliseconds by Solr, so their percentages mean nothing.

| Query | Profile | Before p50 | After p50 | Change | Before p95 | After p95 |
|---|---|---:|---:|---:|---:|---:|
| Common word | narrow (≤ 0.5%) | 26, 25 | 30, 22 | +2% | 81, 64 | 72, 60 |
| Common word | medium (~5%) | 26, 20 | 23, 23 | 0% | 38, 28 | 32, 29 |
| Common word | broad (~50%) | 66, 59 | 68, 62 | +4% | 78, 76 | 94, 80 |
| Common word | everything (100%) | 86, 81 | 86, 83 | +1% | 103, 107 | 108, 94 |
| Rare word | narrow (≤ 0.5%) | 2, 1 | 1, 1 | – | 5, 4 | 3, 2 |
| Rare word | medium (~5%) | 8, 6 | 6, 7 | −7% | 13, 11 | 9, 11 |
| Rare word | broad (~50%) | 21, 17 | 19, 18 | −3% | 30, 28 | 31, 31 |
| Rare word | everything (100%) | 27, 24 | 26, 26 | +2% | 29, 42 | 27, 32 |
| Two words (AND) | narrow (≤ 0.5%) | 3, 3 | 2, 2 | – | 5, 8 | 3, 4 |
| Two words (AND) | medium (~5%) | 8, 8 | 8, 7 | −6% | 11, 10 | 10, 12 |
| Two words (AND) | broad (~50%) | 24, 22 | 22, 21 | −7% | 28, 25 | 26, 27 |
| Two words (AND) | everything (100%) | 32, 29 | 31, 29 | −2% | 41, 32 | 44, 30 |
| Empty search (same request in both) | broad (~50%) | 286, 306 | 319, 311 | +6% | 391, 403 | 471, 388 |
| Empty search (same request in both) | everything (100%) | 468, 493 | 517, 491 | +5% | 586, 581 | 625, 609 |

Hits (the same in every run): common word 1,180 / 14,489 / 180,965 / 323,078 bundles for narrow / medium / broad / everything; rare word 9 / 119 / 1,470 / 2,626; two words 25 / 305 / 3,793 / 6,744.

## Not measured here

- The new syntax itself (`OR`, phrases, `word*`, leading wildcards, fuzzy terms): SEARCH-10.
- Highlighting: the benchmark requests none; the snippet parameters didn't change.
- One run of the "after" tool crashed at start (an `AccessViolationException` inside .NET's socket code, before any request was measured) and was repeated on a fresh index; it is not counted.