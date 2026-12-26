# SEARCH-24: Search and filter whole bundles, not single pages

**PLAN item:** SEARCH-24, done 2026-12-26 (`docs/HISTORY.md`). Slice 1: [report](../benchmarks/SEARCH-24.md).

**Goal:** A search finds a document when the bundle as a whole matches the words and filters, wherever in it they are. The result still opens on the best page.

**Why:** The index has one entry per sheet, and one sheet must match everything today. A claim with "Acme" on page 1 and "warranty" on page 6 isn't found by `Acme warranty`. A filter on a page's or file's own facts has the same problem, and leaving a value out can't work: "not PDF" would still find a bundle holding a PDF and a Word file, through its Word pages.

**What exists (read before writing code):**
- `OpenSearchSearchService.BuildSearchBody`: access filter, `BuildKeyedFilters`, `OpenSearchMainQuery` with `default_operator: and`, `collapse` on `bundle_id`, `inner_hits` for the matching pages, the bundle total as `cardinality`.
- `OpenSearchFacetsQuery`: counts bundles with `cardinality`, or on the anchor sheet (`CountsAnchors`).
- `OpenSearchSheetDocument`, `OpenSearchMapping` (strict, routing by bundle), `SearchIndexConsumer` (locks and writes sheets), the rebuild (`ISearchRebuildSource`), `IndexedSheets` on System status.
- `src/Scrinium.SearchBenchmark` and `docker/search-benchmark.ps1`. Baseline: `docs/benchmarks/facets-benchmark.md` (1M sheets, mean bundle size 4).

## Decisions to confirm at review

The user asked for whole-bundle matching on 2026-12-26 and opened earlier decisions to change. These are proposals until confirmed:

1. **Every word must be somewhere in the bundle**, not on one page. Quoted phrases must still be on one page.
2. **Words close together rank first.** In a 300-page bundle, "Acme" on page 2 and "warranty" on page 280 may be unrelated, so such a bundle still matches but ranks below one with both words on a page.
3. **`-word` leaves out a bundle with that word on any page.** Today only the pages with the word are left out.
4. **Filters match the bundle too.** "PDF" and "Author: Smith" may be met by two different files of one bundle.
5. **The header's "matching pages" total goes away.** The bundle query doesn't know it, and a second count over every match costs time. Each row keeps its own matching pages, now meaning pages with *any* of the words.
6. **The gate below**, in particular an index of at most twice today's size.

## Design

- **One extra entry per bundle**, in the same index and routed like its sheets, with a field that tells the two kinds apart. A separate index would need its own alias, rebuild and health check. The entry holds the bundle's own fields, every distinct value of its sheets' and files' fields, and the text of all pages.
- **The text is its own field** (not `page_text`), one array value per page. The gap OpenSearch leaves between array values keeps phrases from crossing pages, and a sloppy phrase below that gap gives decision 2 its boost. The text is left out of `_source`.
- **A search is two requests.** The first runs on bundle entries: words, filters, access, sort, total. The second takes only the bundles on the current result page and finds each one's best page, matching pages and snippet among its sheets, with any word enough. Both carry the access filter.
- **Excluded words are dropped from the second request.** With any word enough, a `-word` would match every page without it.
- **A bundle found only by its title or a filter** has no matching page: it opens on its first page, without a snippet.
- **Facets run on bundle entries** with plain `doc_count`: exact, no `cardinality`. `bundle_anchor` and `Bundle.AnchorSheetId` are then unused and removed, with a migration.
- **Sorting** by a field with several values uses the newest or oldest upload for the upload sorts, and the first file for title, author and file type.
- **Indexing:** any event for a sheet or bundle also rewrites the bundle's entry from PostgreSQL, under the bundle's lock. A move rewrites both bundles; a deleted bundle loses its entry.
- **Unchanged:** Similar (SEARCH-19) and finding in an open document, which search sheets.

**Rejected:** putting the text on the anchor sheet (one entry with two meanings). **Kept in reserve:** a parent/child join, which stores no text twice. SEARCH-7 measured Solr's join at about 300 ms at 10M sheets; OpenSearch's was not measured. Measure it only if the gate fails on index size.

## Slices

### 1. Benchmark, then stop
- Extend the benchmark to write bundle entries and send the two-request search and the new facets. Production code doesn't change.
- The generator plants word pairs on different pages of one bundle, so hit counts can be checked.
- Run at 1M sheets with mean bundle size 4, before and after on the same machine. Add a run with some very long bundles (up to 1,000 sheets). Report to `docs/benchmarks/SEARCH-24.md`.

| Measured, for users who see everything | Gate |
|---|---|
| Facets request, blank search, p95 | at most 150 ms (POC-6's gate) |
| Both search requests together, two words, p95 | at most 150 ms |
| Index size on disk | at most 2 times the baseline |
| Rewriting the entry of a 1,000-sheet bundle | reported, no gate |

**Stop here, whatever the numbers,** and report them. The user decides whether slices 2 to 4 are built.

### 2. Index
The bundle entry, mapping, consumer, rebuild and System status counts (`IndexedSheets` must not count bundle entries). Reset the dev stack.

### 3. Search and facets
The two requests, facets on bundle entries, the anchor removed, and the search box help text.

### 4. Client, live check and docs
Remove the matching pages total. New live check `bundle-matching`. Update `docs/ARCHITECTURE.md` ("One hit per bundle", "Facets", the anchor row, the glossary) and add a decision row.

## Done when

- **Slice 1:** the report exists, its hit counts match the generator, and the gate table is filled in.
- **Real OpenSearch** (container tests, own token per test):
  - Two words on different pages find the bundle; a phrase across a page break doesn't.
  - A bundle with both words on one page ranks above one with them far apart.
  - `-word` leaves out a bundle with the word on any page, and never adds pages to a row.
  - A bundle the caller can't read never appears, counts, or gives a snippet, in either request.
  - A sort and paging through results neither repeat nor skip a bundle.
  - Facet counts equal the totals of the searches they predict.
- **Consumer and rebuild:** the entry follows an upload into an existing bundle, a move, a property, tag or access change, and a delete; a rebuild gives the same entries.
- **UI live check** `bundle-matching`: upload a document with two words on different pages, search for both, and the result opens on a page with one of them. Screenshots looked at. Then one full run.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1`.

**Files:** slice 1: `src/Scrinium.SearchBenchmark/`, its tests, `docs/benchmarks/`. Slices 2 to 4: `src/Scrinium.Infrastructure/Search/`, `src/Scrinium.Worker/Handlers/SearchIndexConsumer.cs`, `src/Scrinium.Core/Models/`, `src/Scrinium.API/Endpoints/SearchEndpoints.cs`, the client's search view model, and their tests.

**Out of scope:**
- New filters (SEARCH-27) and excluding values (SEARCH-23), which build on this.
- Typo matching (SEARCH-26) and suggestions (SEARCH-25).
- Removing the bundle's fields from the sheet entries.
- New packages.

## Decided during build

**Slice 1 (2026-12-26).** The user asked to implement the spec as written. The six decisions above only take effect in slices 2 to 4.

- **Result:** speed passed (facets 8 ms, two words 15 ms p95). Size is 1.4 times today's when merged, but 2.8 times right after loading long bundles, above the gate. Report: `docs/benchmarks/SEARCH-24.md`.
- **Size is reported twice,** as loaded and merged. OpenSearch keeps a temporary copy of every document when a field is left out of `_source`.
- **A fixed bonus (50) for all words on one page,** instead of a boosted sloppy phrase, whose score fades with distance. 2,000 positions between pages.
- **A blank search sends one request:** the entry holds the first page's id.
- **The baseline index holds production's fields only,** without the benchmark's older ACL fields, so the size comparison is fair.
- **"Two words" is measured twice,** with common words and with planted pairs; the gate takes the slower.

**Slices 2 to 4 (2026-12-26).** The user saw the report and approved building them, which confirmed the six decisions.

- **The dev stack was reset.** The schema (`DropBundleAnchorSheet`) and the index mapping changed.
- **Gap 2,100, slop 2,000:** query text loses its stop words, so the slop needs some room below the gap.
- **Title and author sort by the first file that has one,** the file type by the first file.
- **File facts in a row** (file name, upload date) are the opened page's, except when sorting by title, author, file type or upload date: then they are the values it was sorted by.
- **A row whose words are only in its title or file name** shows no matching pages; a search without words counts all its pages.
- **`scope=page`** on `GET /api/search` keeps "every word on one page" for finding in an open document.
- **The upload histogram has `hard_bounds`:** an entry holds all its upload dates, also those outside the shown span. The upper bound is exclusive, so it is the day after.
- **System status counts one search** per search, with the time of both requests added up.
- **The benchmark keeps the requests from before SEARCH-24** (`PreviousRequests`), so its baseline can still be measured.
- **Finding in a document opened from such a search** can say "No matches" (SEARCH-29).
- **Not measured:** uploading a 1,000-sheet document rewrites its entry about once per batch of 100 messages, about 10 times.