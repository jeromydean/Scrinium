# SEARCH-24 slice 1: one index entry per bundle, measured

Measured 2026-12-26 with `Scrinium.SearchBenchmark --suite bundles` on OpenSearch 3.10.1 (one node, one shard, no replicas, 4 GiB heap). The same 1,000,000 generated sheets were loaded into two indexes on one node: today's, and one with an extra entry per bundle. Every query went to both. Full tables: [mean bundle size 4](SEARCH-24-mean4.md), [with bundles of up to 1,000 sheets](SEARCH-24-long.md).

**Result: both speed gates passed by a wide margin. The size gate depends on when the index is measured:** about 1.4 times today's size once merged, but up to 2.8 times right after a bulk load.

## Gate

For users who see everything, a new user each time. Times are OpenSearch's own (`took`), p95.

| Measured | Gate | Mean size 4: today → bundle entries | Long bundles: today → bundle entries | Result |
|---|---|---:|---:|---|
| Facets request, blank search | at most 150 ms | 71 → 8 ms | 103 → 7 ms | passed |
| Both search requests together, two words | at most 150 ms | 14 → 15 ms | 20 → 13 ms | passed |
| Index size, right after loading | at most 2 times | 1,278 → 2,338 MiB (1.83) | 1,231 → 3,449 MiB (2.80) | **failed with long bundles** |
| Index size, merged into one segment | at most 2 times | 1,260 → 1,731 MiB (1.37) | 1,222 → 1,716 MiB (1.40) | passed |
| Writing the entry of a 1,000-sheet bundle again | reported | – | 30 ms p50, 41 ms p95 | – |

## What it finds

Bundles found, on average, by users who see everything (mean size 4):

| Search | Today | Bundle entries |
|---|---:|---:|
| Two common words | 674 | 3,917 |
| A planted pair of words (one page, two pages, or first and last page) | 812 | 1,656 |
| The same pair in quotes | 812 | 812 |
| `first -second` | 1,655 | 811 |

All 2,500 measured and warm-up answers per run matched the generated text exactly: the total, each result's number of matching pages, and bundles with both words on one page first. A quoted phrase never matched across a page break.

## Why the size varies

The design leaves the bundle text out of `_source`. OpenSearch then stores a second, complete copy of every document (`_recovery_source`), sheets included, until a merge drops it. A small separate test confirmed this: the same 3,000 documents took 11.1 MB with the copy and 6.3 MB without.

- An index in use lies somewhere between the two sizes, depending on how much has been merged. That wasn't measured over time.
- After a rebuild, plan disk space for about 3 times today's index, beside the old index that is still there.
- The copy can be turned off for one field (`_source.recovery_source_excludes`). **Not recommended without a test with replicas:** a maintainer describes it as the default way replicas sync with the primary since 2.x ([OpenSearch issue 13490](https://github.com/opensearch-project/OpenSearch/issues/13490)), and the [`_source` documentation](https://docs.opensearch.org/latest/mappings/metadata-fields/source/) doesn't mention the setting. A replica restored that way might lack the bundle text.

## What to know before building slices 2 to 4

- **A blank search needs one request, not two,** if the entry also holds the id of the bundle's first page. Measured that way: 27 → 5 ms p95.
- **"Words close together first" needs a fixed bonus.** A sloppy phrase's own score fades to almost nothing over a hundred words. The benchmark adds 50 points when all words are on one page (a title match adds 100), with 2,000 positions between pages.
- **A large upload rewrites its entry several times.** The Worker takes 100 events at a time, so a 1,000-sheet upload would rewrite the entry about 10 times (from reading the code, not measured). At 30 ms each that is small, but reading the text from PostgreSQL comes on top.

## Limits

- Generated text, about 150 words a page, one file per bundle. Real pages are often longer, and bundles with several files have more values per entry.
- One search at a time, 60 per data point. No parallel load, no writes during searches, no replicas, and nothing above 1M sheets.
- PostgreSQL reads and the API's own time aren't included.
- Round trips are in the full tables. Some writes show about 45 ms more there than in OpenSearch's own time, whatever their size; that comes from the connection to the container.

## Run it again

Each takes about four minutes. The second replaces the first one's data.

```powershell
.\docker\search-benchmark.ps1 -Sheets 1000000 -Report docs\benchmarks\SEARCH-24-mean4.md -- --suite bundles --mean-bundle-size 4 --requests 60
.\docker\search-benchmark.ps1 -Sheets 1000000 -Report docs\benchmarks\SEARCH-24-long.md -- --suite bundles --mean-bundle-size 4 --long-bundle-share 0.002 --requests 60
.\docker\search-benchmark.ps1 -Remove
```
