# POC-6: Facets (counts, Uploaded by, local days)

**PLAN item:** Roadmap §0, milestone POC-6: SEARCH-8 (landing page and facet cost), SEARCH-4 (facet counts, Carvana style), UI-11 (Uploaded by filter), SEARCH-6 (date filters by the user's local day). One spec for the milestone. **Status:** ready. Written 2026-12-23, and every open question was settled with the user the same day (**Decided at review**). Implementation happens in a later session, so this spec is meant to be complete: anything still unclear during the build goes in **Decided during build**, decided the way that best fits the decisions below, and is not asked again unless it contradicts one.

**Goal:** In the search filter panel, every option of Document type, File type, Tags, Uploaded by and "Routed to me" shows how many documents it would match. The counts follow the Carvana model: picking an option keeps the other options' counts in the same section. An uploads histogram under Uploaded sets the upload range when a bar is clicked. Date filters use the user's own day. The landing screen stays the blank search (newest documents first), now with counts, and a benchmark at 1M sheets confirms it is fast enough.

**Needs:** POC-5 (document type and tag filters, `ListNameCache`), POC-5b ("Routed to me", `IAccessTagRepository.ListRemovableByAsync`), POC-3 (principals, `IPrincipalRepository.GetByIdsAsync`), POC-4 (charts with LiveCharts in `SystemStatusView`, admin stats' `tz` parameter).

## How to build it

Six slices, in order (slice 4 was added after slice 3). Each slice writes every test its **Done when** lists. The test runs are tiered, as in POC-5:

- **While building a slice:** only the test projects it touches, with `--filter`.
- **At the end of each slice (the slice check):** `dotnet format`, `dotnet build`, the full `dotnet test`, and `.\docker\container-tests.ps1 -Filter <Class>` for each container test class the slice adds or changes. Pipe test output through a filter that keeps summary lines and failures only (e.g. `| Select-String -Pattern 'Passed!|Failed!|error|\[FAIL\]'`).
- **After slice 6 (the full Definition of done):** the whole sequence from `AGENTS.md`, including the full `.\docker\container-tests.ps1` and the `facets` live check. Copy the command summary lines into the final reply only.

Every faceted field already exists in the index as a `keyword` or `date` (`document_type`, `tags`, `content_type`, `uploaded_by`, `uploaded_at`). Slice 4 adds one migration (`Bundle.AnchorSheetId`) and one mapping field (`bundle_anchor`), so the dev stack needs a reset from slice 4 on.

1. **Facets query and benchmark (SEARCH-8, the measuring half of SEARCH-4).** Build the production facets request as pure code, extend the benchmark to send it, and run it at 1M sheets with mean bundle size 4. **Gate:** see the slice.
2. **Local days (SEARCH-6).** The `tz` parameter on search, applied to every day filter.
3. **Facets API (SEARCH-4, UI-11's server half).** `GET /api/search/facets` with uploader names.
4. **Anchor sheet for bundle-level facets** (added by the user after slice 3, 2026-12-23). One flagged sheet per bundle, so document type, tags and "Routed to me" count with `doc_count`.
5. **Filter panel counts, Uploaded by and the histogram (SEARCH-4, UI-11).**
6. **Live check, docs and PLAN.**

## What exists (read before writing code)

- **Search request:** `API/Endpoints/SearchRequestParser.TryParse` → `SheetSearchRequest(Query, Offset, Limit, Filters, Sort, MatchingPages)`. `Core/Models/SheetSearchFilters` holds the filters (`ContentTypes`, `UploadedFrom/To`, `CreatedFrom/To`, `UploadedBy` (principal id strings), `DocumentTypeIds` + `IncludeUntyped`, `TagIds`, `RoutedToMe`, `RoutedTagIds`, …). `SearchEndpoints.SearchAsync` fills `RoutedTagIds` from `IAccessTagRepository.ListRemovableByAsync` and returns an empty result when the caller has none.
- **OpenSearch body:** `Infrastructure/Search/OpenSearch/OpenSearchSearchService.BuildSearchBody`: access `terms` filter on `access_tokens`, then `BuildFilters(filters)` (one clause per filter, in property order), `OpenSearchMainQuery` for `q`, `collapse` on `bundle_id`, the bundle total as `cardinality` (`CardinalityPrecisionThreshold` 40,000). `DayRange` compares whole **UTC** days (`strict_date`, `||/d`). `DocumentTypeFilter` handles `none`. Field names are in `OpenSearchFields`.
- **Time zones:** `AdminStatsEndpoints.ZoneOf(tz)` turns an IANA id into a `TimeZoneInfo` (UTC when blank, `null` when unknown or not IANA) with `BadTimeZoneDetail`.
- **Names:** `ListNameCache` resolves tag and type names for hits. `IPrincipalRepository.GetByIdsAsync` resolves principals; `MeResponse.PrincipalId` is the caller.
- **Client:** `IScriniumApiClient.SearchAsync(query, filters, sort, offset, limit, ct)`, `Api/SearchFilters` (already has `UploadedBy`), `Api/SearchFileTypes.All` (15 entries, one content type each). `SearchViewModel` (generation counter, 300 ms filter debounce, `ChangeFiltersAndSearchAsync`, `_hasResults`). `SearchFiltersViewModel` (`DocumentTypeOptions`, `TagOptions` as `MetadataFilterOption`, `FileTypes` as `SearchFileTypeOption`, presets, `RoutedToMe`, `ShowArchived`, `TryBuild`). `SearchFilterChips`. `MainWindowViewModel` runs a blank search after sign-in.
- **Desktop:** `Views/Search/FilterPanel.axaml` (its header comment says "No counts until SEARCH-4"), `PlannedFeatures.UploadedBy` (UI-11) shown as a `PlannedSection`. Charts: `Views/Settings/SystemStatusView.axaml` uses LiveCharts `CartesianChart` (copy its styling for light and dark).
- **Benchmark:** `src/Scrinium.SearchBenchmark` (`docker/search-benchmark.ps1`), `QueryKind.Facet` sends one `terms` on `file_ext` with a bundle `cardinality` (`OpenSearchBenchEngine`), `--mean-bundle-size`, results in `docs/benchmarks/search-benchmark.md`. Its tests are in `tests/Scrinium.SearchBenchmark.Tests`.
- **Concept:** `design/ui-revamp/02-search-light.png` / `-dark.png`: counts right-aligned and muted beside each option, the uploads histogram under the Uploaded chips, Uploaded by with "Me" first.

## Decided at review (the user, 2026-12-23; don't revisit)

1. **The landing screen stays the blank search.** After sign-in the app keeps running a blank search (newest documents first), now with counts. Browsing by filters with nothing typed is a core use, so there is no separate start panel and no "type something first". SEARCH-8's cheaper landing page (no exact count, a cached first page) is **not** built. The benchmark in slice 1 confirms the numbers.
2. **Performance gate, measured, not speculative.** Slice 1 reruns the benchmark at 1M sheets with mean bundle size 4 and the real facets request. **If the facets request's p95 (QTime, distinct users) is above 150 ms for users who see everything, stop after slice 1 and report the numbers to the user before building slices 3 to 5.** No cache or fallback is built in POC-6 either way. A 10M-sheet run stays an optional later sizing check (decided 2026-12-22).
3. **Counts come from a separate request.** `GET /api/search/facets` takes the same parameters as `GET /api/search`. Results never wait for counts; the client asks for counts after each search answers. Paging and sort changes don't ask again.
4. **Which options show:**
   - **Short fixed lists keep every option, with 0 muted:** Document type (every active type, plus "No type") and File type (all 15 of `SearchFileTypes.All`). The layout doesn't jump as counts change.
   - **Long lists show the selected options plus the top 10 by count** (count above 0), then a **"Show all"** link: Tags and Uploaded by.
   - A selected option always shows, with its count (even 0).
5. **Uploaded by finds people only among uploaders.** "Me" always shows first (with its count, even 0), then the top uploaders in the current results, then "Show more". There is no directory search, so the panel never reveals a name beyond the people whose documents the caller can already see.
6. **Uploads histogram:** the bars span the selected Uploaded range, or the last 30 days when none is set. The interval is a **day** for spans up to 62 days, a **week** up to 366 days, otherwise a **month**. Clicking a bar sets the Uploaded range to that bar's period and searches.
7. **Count accuracy:** each option's count is `cardinality` on `bundle_id` with **`precision_threshold` 3,000**: exact up to 3,000 documents per option, within about 1% above. The result total keeps 40,000 (SEARCH-12). No "≈" marker.
8. **"Routed to me" and "No type" get counts too.**

## Choices this spec makes (settled; follow them)

1. **Facet model** (`docs/ARCHITECTURE.md` "Search and metadata model", unchanged in substance): the facets request has `size: 0`. Its `query` is the main query (`q`) plus the access filter only. The aggregations are as follows:
   - each facet is a `filter` aggregation holding **every request filter except that facet's own**, with the facet's buckets under it;
   - every bucket counts **distinct bundles** (`cardinality` on `bundle_id`, threshold 3,000), so a 10-sheet bundle counts once;
   - a bundle counts under a value when any of its matching sheets has it.

   Filters that aren't facets (document number, file name, author, created dates, file metadata) apply to every facet.
2. **Which filter is each facet's own:**

   | Facet | Its own filter (left out of its counts) | Buckets |
   |---|---|---|
   | Document type | `DocumentTypeIds` + `IncludeUntyped` | `terms` on `document_type` + a `missing` aggregation for "No type" |
   | File type | `ContentTypes` | `terms` on `content_type` (size 50) |
   | Tags | `TagIds` (not `RoutedTagIds`) | `terms` on `tags` |
   | Uploaded by | `UploadedBy` | `terms` on `uploaded_by` |
   | Uploaded histogram | `UploadedFrom` / `UploadedTo` | `date_histogram` on `uploaded_at` |
   | Routed to me | `RoutedToMe` (its `RoutedTagIds`) | one `filter`: `terms` on `tags` with the caller's routed tag ids |

3. **Top N with selected options:** *(changed during build: ordered by matching sheets, not bundles; see Decided during build)* `terms` for Tags and Uploaded by are ordered by the bundle `cardinality` sub-aggregation, descending (`"order": {"bundles": "desc"}`), then by key, with `size` = the request's limit. The index has one primary shard, so the order is exact. Selected values (and, for Uploaded by, the caller) beyond the top N get their counts from a second `terms` aggregation with `include` = those values, under the same `filter`. The parser merges the two, without duplicates. Document type and file type use `size` 200 and 50 (all values).
4. **Histogram details:** `calendar_interval` `day`, `week` or `month`. `time_zone` is the request's `tz`, `min_doc_count` 0, and `extended_bounds` span the whole histogram, so empty periods are bars of 0. Weeks start on Monday (OpenSearch's default). The aggregation also carries a `range` filter for the histogram span, so uploads outside it aren't bucketed. The span comes from a pure `UploadHistogramSpan.For(DateOnly? from, DateOnly? to, DateOnly today)` in Core:
   - `to` defaults to today; a missing `from` is `to` minus 29 days;
   - the interval is picked from the span length (decision 6);
   - the span is widened to whole weeks or months for those intervals;
   - "today" is the caller's day in `tz`, from `TimeProvider`.
5. **Local days (SEARCH-6):**
   - `GET /api/search` and `GET /api/search/facets` take `tz` (an IANA id; blank means UTC; anything else is 400 with "tz must be an IANA time zone, such as Europe/Berlin.").
   - Move `ZoneOf` and its message out of `AdminStatsEndpoints` into one shared place (`API/Endpoints/TimeZoneParameter`), used by the stats endpoints too.
   - `DayRange` sends the zone as the `range` query's `time_zone`, so `uploadedFrom`/`uploadedTo` **and** `createdFrom`/`createdTo` mean the caller's days. Pass the zone's IANA id: convert a Windows id with `TimeZoneInfo.TryConvertWindowsIdToIanaId`.
   - The desktop sends `TimeProvider.LocalTimeZone` as IANA on every search and facets request (a pure `IanaTimeZone.IdOf(TimeZoneInfo)` in `Scrinium.Client`). It leaves `tz` out when there's no IANA id.
6. **Uploader names:** the facets endpoint resolves the uploader buckets' principal ids with `IPrincipalRepository.GetByIdsAsync` in one call:
   - users and services show their display name;
   - the caller is marked `isMe` and is listed even with 0;
   - an id with no principal shows as "Unknown user".

   Only ids that appear in buckets are resolved, so no other name leaves the server.
7. **Counts in the client** are kept until the next answer arrives, so nothing flickers. Answers for an older search are dropped (same generation idea as `SearchViewModel`). When the facets request fails, counts are hidden, the panel says "Counts unavailable" (muted, with the error in the tooltip), and filters keep working. The next search asks again.
8. **Archived types and tags** get counts only when shown, under "Show archived" or when selected, as POC-5 shows them.
9. **Numbers** use the current culture with thousands separators (`N0`). Each option's accessible name includes its count ("Contract, 402 documents, document type filter").

## Slice 1: Facets query and benchmark

1. **Core types** (`Core/Models`):
   - `SheetFacetRequest(string Query, SheetSearchFilters Filters, string TimeZoneId, UploadHistogramSpan Histogram, int TagLimit, int UploaderLimit, string? CallerPrincipalId)`;
   - `UploadHistogramSpan(DateOnly From, DateOnly To, HistogramInterval Interval)` with the pure `For(...)` of choice 4;
   - `SheetFacetResult` with `DocumentTypes` (id or null for "No type", count), `FileTypes` (content type, count), `Tags` (id, count), `Uploaders` (principal id, count), `RoutedToMe` (count, or null when the request had no routed tags), `Uploaded` (interval, buckets of period start and count) and `TookMs`;
   - `ISearchService.GetFacetsAsync(SheetFacetRequest, IEnumerable<string> tokens, CancellationToken)`. No tokens returns an empty result without calling the index (fail closed, like `SearchSheetsAsync`).
2. **Builder** (`Infrastructure/Search/OpenSearch/OpenSearchFacetsQuery`, pure, static):
   - `Build(SheetFacetRequest, tokens)` returns the body of choices 1 to 4, or `null` without tokens;
   - `Parse(json)` returns the result.

   Refactor `OpenSearchSearchService.BuildFilters` so each clause is tied to a key (an `internal enum SearchFilterKey`, one per row of choice 2 plus "other"). The facets builder can then leave one out, and `BuildSearchBody` still sends exactly the same clauses as before (its tests must pass unchanged). `GetFacetsAsync` posts the body to `_search` like `SearchSheetsAsync`.
3. **Benchmark** (`Scrinium.SearchBenchmark`):
   - The generator fills the production fields: `document_type` (30 types, Zipf, 10% without), `tags` (0 to 3 of 300 tags per bundle, Zipf, the same on every sheet of a bundle), `uploaded_by` (500 uploaders, Zipf, per bundle), `uploaded_at` (over the 3 years before the run, more recent uploads more common, per bundle) and `content_type` (from the existing extension), if any of them is missing.
   - `QueryKind.Facet` sends the production body from `OpenSearchFacetsQuery.Build` (blank `q`, no filters, 30-day histogram, limits 10). A new `QueryKind.FacetFiltered` adds one selected type, one selected tag and the last 30 days. Both go through the existing report tables.
   - The engine keeps its own index settings. Only the request body comes from production code.
4. **Run** `.\docker\search-benchmark.ps1 -- --mean-bundle-size 4` (1M sheets, the defaults otherwise). Write the report to `docs/benchmarks/facets-benchmark.md` (`--report`). Keep `search-benchmark.md` as it is.
5. **Gate (decision 2):** read "Empty search with facet" for "everything (100%)", distinct users, QTime p95.
   - **150 ms or less:** go on; note the number in **Decided during build**.
   - **Above 150 ms:** finish the slice check, then stop and report the numbers and the slowest facet to the user. If a quick per-facet run shows which facet is the cost, include that.

**Done when (slice 1):**
- Pure tests (`Scrinium.Core.Tests`) for `UploadHistogramSpan.For`:
  - nothing given (the last 30 days by day);
  - 62 days (day), 63 days (week), 366 days (week), 367 days (month);
  - only `from`, only `to`;
  - widening to whole weeks and months;
  - `from` after `to` (`ArgumentException`).
- Pure tests (`OpenSearchFacetsQueryTests`, `Scrinium.Infrastructure.Tests`):
  - each facet's `filter` leaves out exactly its own filter and keeps the others, `q` and the access filter;
  - "No type" as `missing`, and `IncludeUntyped` left out only of the type facet;
  - Routed to me present only with routed tags;
  - the top-N order and the `include` aggregation for selected values and the caller;
  - the histogram's interval, `time_zone`, `extended_bounds` and range;
  - `precision_threshold` 3,000;
  - no tokens gives `null`;
  - `Parse` merges top-N and selected without duplicates, reads empty and missing aggregations, and reads `took`.
- `OpenSearchSearchServiceTests` still pass unchanged, so the search body is the same.
- Benchmark tests (`Scrinium.SearchBenchmark.Tests`) for the new generated fields (per bundle, deterministic for a seed) and for the facet query kinds' bodies.
- Container test `OpenSearchFacetsTests` (own index per class, own token per test):
  - counts are distinct bundles, with a 3-page bundle counted once;
  - OR within a facet: selecting type A keeps type B's count, and the tag counts reflect type A;
  - "No type";
  - Routed to me;
  - top N plus a selected value outside it;
  - histogram buckets in `Europe/Berlin` around midnight UTC (an upload at 23:30 UTC on 1 Dec counts on 2 Dec), with zero-filled days.
- `docs/benchmarks/facets-benchmark.md` written; the gate result recorded. Slice check passes.

## Slice 2: Local days (SEARCH-6)

1. `TimeZoneParameter` (choice 5); `AdminStatsEndpoints` uses it; its tests still pass.
2. `SearchRequestParser` reads `tz` into `SheetSearchRequest.TimeZoneId` (default `"UTC"`). The bad-zone error is the shared message.
3. `OpenSearchSearchService.DayRange` takes the zone id and adds `time_zone` (left out for UTC, so the UTC body stays as it is today).
4. Client: `ScriniumApiClient.SearchAsync` sends `tz` from the injected `TimeProvider` (`IanaTimeZone.IdOf`). The Uploaded presets already use the local day (`SearchViewModel.Today`).
5. Update the endpoint's OpenAPI `Description` (`tz`: day filters and the histogram use this zone).
6. `ResultRowCheck` has a comment saying the server compares UTC days (SEARCH-6). Change it to say local days.

**Done when (slice 2):**
- Parser tests: `tz` blank, a valid IANA id, a Windows id (accepted and converted, or refused: follow what `ZoneOf` does today and test it), an unknown id (400).
- `OpenSearchSearchServiceTests`: `time_zone` on the uploaded and created ranges, and no `time_zone` for UTC.
- `IanaTimeZone` tests: an IANA zone, a Windows zone converted, UTC.
- `ScriniumApiClientTests`: `tz` sent from a `FakeTimeProvider` with a set local zone.
- Container test in `OpenSearchSearchTests`: `uploadedFrom`=`uploadedTo`=2 Dec with `tz=Europe/Berlin` finds an upload at 23:30 UTC on 1 Dec, and without `tz` doesn't.
- Slice check passes.

## Slice 3: Facets API

1. **`GET /api/search/facets`** (`SearchEndpoints`, authorized; 403 without tokens, like search):
   - Parameters: everything `GET /api/search` takes (`q`, every filter, `routedToMe`, `tz`), parsed by the same `SearchRequestParser` (`offset`, `limit`, `sort` and `pages` are accepted and ignored). Plus `tagLimit` and `uploaderLimit` (1 to 200, default 10; `SearchRequestParser.TryParseFacets` or a small sibling, same error style).
   - Routed tags: the endpoint always loads `ListRemovableByAsync` for the caller. They are used as the Routed to me count's filter, and as the `RoutedTagIds` filter only when `routedToMe=true`. With `routedToMe=true` and no routed tags, answer the empty response (all counts 0, `routedToMe` null), as search answers empty.
   - The histogram span: `UploadHistogramSpan.For(uploadedFrom, uploadedTo, today in tz)`.
   - Response `SearchFacetsResponse`:
     - `documentTypes: [{ id (null = no type), count }]`;
     - `fileTypes: [{ contentType, count }]`;
     - `tags: [{ id, count }]`;
     - `uploadedBy: [{ principalId, displayName, isMe, count }]`;
     - `routedToMe: count | null`;
     - `uploaded: { interval: "day"|"week"|"month", timeZone, buckets: [{ start: "yyyy-MM-dd", count }] }`;
     - `tookMs`.

     Tag and type names are not repeated: the client has the lists.
2. Uploader names (choice 6).
3. OpenAPI description for the endpoint: the facet model in two sentences, the limits, and that counts are exact up to 3,000 per option.

**Done when (slice 3):**
- Endpoint tests (`Scrinium.API.Tests`, fake `ISearchService`):
  - parameters reach `GetFacetsAsync` (filters, `tz`, limits, histogram span from a `FakeTimeProvider` in `Europe/Berlin`);
  - the limits' 400s;
  - 401 and 403;
  - routed tags used for the count, and as a filter only with `routedToMe=true`;
  - the empty answer for `routedToMe=true` without routed tags;
  - uploader names resolved in one call, "You" not used (`isMe` instead), "Unknown user", the caller added with 0;
  - the JSON shape.
- A container test runs the endpoint's service path end to end over `OpenSearchFacetsTests`' data, through `OpenSearchSearchService.GetFacetsAsync`.
- Slice check passes.

## Slice 4: Anchor sheet for bundle-level facets (added by the user, 2026-12-23)

**Why:** document type and tags are bundle properties, copied onto every sheet. With a blank `q`, counting one sheet per bundle with a plain `doc_count` gives the same counts as the per-bucket `cardinality`, at a fraction of the cost. Ad hoc at 1M sheets, the facets request drops from 115 to 68 ms p95 (123 to 81 with 5,000 tags and 2,000 uploaders). File type, Uploaded by and the histogram keep `cardinality`. Those values belong to each sheet's own upload, and a bundle can hold several uploads (an upload can append to a bundle; later, page moves mix bundles further). So only the hybrid is exact (decided with the user; the "full" version, with bundle-wide value sets on the anchor, was turned down because every move would have to recompute it).

**The rule: exactly one anchor sheet per bundle.** Which sheet it is doesn't matter, because the counted values are the same on every sheet of the bundle.
- A new bundle's first attached sheet becomes its anchor. Appending sheets never changes it.
- (API-1, after the POC; noted in PLAN.md) A sheet that leaves its bundle (moved, made into a new bundle, deleted) hands the anchor to one remaining sheet when it was the anchor. That sheet is re-indexed with the flag. A sheet moved into a bundle arrives without it. A new bundle made from moved sheets gets one.

**Build:**
1. **Model:** `Bundle.AnchorSheetId` (nullable `Identity`, set once when the bundle gets its first sheet). The EF migration is generated. `AttachStage` sets it under the bundle lock when it is null.
2. **Index:** a `bundle_anchor` `boolean` field in `OpenSearchMapping`, written `true` on the anchor sheet only (`SheetIndexEntry` gets `IsBundleAnchor`, set by `SheetIndexEntryBuilder` from the bundle). This is a mapping change, so the dev stack needs a reset (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`); say so in the notes. The online rebuild (SEARCH-3) writes it as well.
3. **Facets query:** a facet counts anchor sheets with `doc_count`, adding a `term` on `bundle_anchor` to its `filter` and dropping the `cardinality`, when **`q` is blank and every clause in its filter is bundle-level**: document type, tags, routed tags, document numbers. This applies to Document type (with "No type" as `missing`), Tags (top N and selected) and Routed to me. Otherwise, and always for File type, Uploaded by and the histogram, it counts as built in slice 1. `SearchFilterKey` gains whether a key is bundle-level. `Parse` reads `bundles.value` when present, otherwise `doc_count`.
4. **Benchmark:** the generator writes `bundle_anchor` on each bundle's first sheet. Regenerate both indexes (`scrinium-bench`, `scrinium-bench-hc`) and rerun both reports (`facets-benchmark.md`, `facets-benchmark-high-cardinality.md`). Record the numbers in **Decided during build**.

**Done when (slice 4):**
- `OpenSearchFacetsQueryTests`:
  - blank `q` without filters: type, tags and routed use the anchor `term` and no `cardinality`, while file type, uploaders and the histogram keep it;
  - a selected type keeps tags on anchors;
  - a content type, uploader, uploaded range, file name, author, created date or file metadata filter, or a non-blank `q`, sends the facet back to `cardinality`;
  - `Parse` reads `doc_count` buckets.
- `SheetIndexEntryBuilder` / `OpenSearchSheetDocument` tests: the flag only on the anchor sheet. Attach tests: the first attach sets the anchor and an append doesn't change it.
- Migration tests pass. A `MigrationTests` container check that the column exists.
- Container tests in `OpenSearchFacetsTests`: the counts with and without anchors are equal over the same data, including a two-upload bundle with mixed content types (the type facet with a content type filter falls back and still counts that bundle once). Indexing a real bundle through `SearchIndexConsumer` flags one sheet.
- Benchmark tests for the generated flag. Slice check passes.

## Slice 5: Filter panel counts, Uploaded by and the histogram

1. **API client:** `IScriniumApiClient.GetSearchFacetsAsync(string query, SearchFilters filters, int tagLimit, int uploaderLimit, CancellationToken ct)` → `SearchFacets` (records mirroring the response), sending `tz` like search.
2. **`SearchViewModel`:**
   - After each search answers (first page only), ask for facets with that search's query and filters (choice 7), with limits 10, or 200 for a section whose "Show all" is on.
   - Facets have their own generation; a new search cancels the facets request in flight.
   - `HasFacets`, `FacetsError`.
3. **Pure merging** (`Scrinium.Client`, `FacetOptions`, tested directly): turns the lists, the selection and a `SearchFacets` into each section's rows:
   - short lists keep all options with their count (0 when absent);
   - long lists keep the selected options plus the top 10, or all with "Show all";
   - archived options only when shown;
   - "No type" last in Document type;
   - "Me" first in Uploaded by.

   `MetadataFilterOption` and `SearchFileTypeOption` get `Count` (`long?`, null while unknown) and `CountText`.
4. **Uploaded by (UI-11):**
   - Remove `PlannedFeatures.UploadedBy` and the planned section.
   - Add an "UPLOADED BY" section: check boxes from `FacetOptions` ("Me", then names), each with its count; "Show more" switches to limit 50 and asks again.
   - The filter sends the principal ids in `uploadedBy` (the caller's id from `GET /api/me`). Selected people are remembered with their names, so a selected person stays listed with their name when they drop out of the top uploaders.
   - Chips: "Uploaded by: Me", "Uploaded by: Jordan Lee, Sam Patel". `Remove(SearchFilterKind.UploadedBy)` clears it. Clear all clears it.
5. **Counts in the panel:** right-aligned muted counts on Document type, File type, Tags (inside the chip: "Finance 12") and Uploaded by. 0 counts muted, and the option stays clickable. "Routed to me (7)" on the toggle. "Show all" and "Show less" links under Tags and Uploaded by, shown only when there are more. "Counts unavailable" line (choice 7). Update the panel's header comment.
6. **Histogram** (`UploadHistogram` control in `Views/Search`, LiveCharts column series styled like `SystemStatusView`, about 60 px high, under the Uploaded chips):
   - one bar per bucket;
   - tooltip "18 Dec 2026: 34 documents" (weeks "Week of 14 Dec 2026", months "Dec 2026");
   - a click on a bar sets `UploadedFrom`/`UploadedTo` to the bar's period, clears the preset, opens the Range pickers and searches;
   - the accessible name summarizes it ("Uploads per day, 1 Dec to 30 Dec 2026; most on 18 Dec, 52"); the Range pickers are the keyboard route;
   - hidden while there are no facets.

   The click-to-range logic is a pure method (`UploadHistogramBar.Range(start, interval)`) in `Scrinium.Client`.

**Done when (slice 5):**
- `FacetOptionsTests`:
  - short lists keep zeros;
  - top 10 and "Show all";
  - selected outside the top kept with count 0;
  - archived only when shown;
  - "Me" first even with 0;
  - "No type" last;
  - null counts before the first answer.
- `SearchViewModelTests` (Moq `IScriniumApiClient`):
  - facets asked after a search with the same query and filters, not after paging or sort;
  - a stale facets answer dropped;
  - failure sets `FacetsError`, filters still work;
  - "Show all" asks with limit 200;
  - clicking a histogram bar sets the range and searches.
- `SearchFiltersViewModelTests` and `SearchFilterChipsTests` for Uploaded by (build, chips, remove, clear). `UploadHistogramBar` tests (day, Monday week, month, last day of month). `ScriniumApiClientTests` for the facets call (query string with repeats and `tz`, JSON read).
- Headless `MainWindowTests` with real clicks and screenshots, light and dark:
  - counts shown beside options;
  - ticking a type keeps the other types' counts;
  - Uploaded by "Me" filters;
  - "Show all" on Tags;
  - a histogram bar click sets the Uploaded chip;
  - "Counts unavailable".
- `PlannedCheck` and the planned-part tests updated for the removed `UploadedBy`.
- Slice check passes.

## Slice 6: Live check, docs and PLAN

1. **Live check `facets`** (`Desktop.LiveCheck/Checks/FacetsCheck.cs`, registered in `Program.Checks`; copy `DocumentPropertiesCheck`'s setup). It creates a fresh type and tag, then uploads two documents, one with that type and tag. The checks, each a `PASS`/`FAIL`:
   - the type shows a count of 1;
   - ticking it keeps another type's count and narrows the tag counts;
   - "Me" under Uploaded by counts both uploads;
   - today's histogram bar exists, and clicking it sets "Uploaded: <today>" and keeps both documents;
   - with the PC's time zone, today's local filter finds the upload.

   Screenshots of the panel, light and dark. Look at them and compare with `design/ui-revamp/02-search-light.png`.
2. **Docs:**
   - `docs/ARCHITECTURE.md` "Search and metadata model", "Facets" bullet: say it's built, with a separate facets request, precision 3,000 per option, top N ordered by sheets (see Decided during build) plus selected values, and local days with `tz`. Add decision rows for "Landing stays the blank search" (decision 1) and "Uploaded by lists only uploaders" (decision 5).
   - `docs/benchmarks/facets-benchmark.md` and `facets-benchmark-high-cardinality.md` linked from SEARCH-8's history entry.
   - `docs/ARCHITECTURE.md`: the anchor sheet (one per bundle, which facets count it, the move rules), as a decision row. `INGESTION.md` §4: the `bundle_anchor` field and `Bundle.AnchorSheetId`.
3. **PLAN.md:**
   - move SEARCH-8, SEARCH-4, UI-11 and SEARCH-6 to `docs/HISTORY.md` when verified;
   - in SEARCH-23 replace "Counts follow POC-6's facet model" with what was built (the facets endpoint);
   - overwrite **Current focus** (next: POC-7).

**Done when (slice 6):** the full Definition of done (all container tests) and the `facets` live check pass, the screenshots have been looked at, and the docs and PLAN are updated.

## Out of scope

- Any (OR) and All (AND) modes within a filter, and "No tags" (SEARCH-23).
- Facets on created dates, authors, file metadata pairs (`file_meta`), FIELD-1's typed fields and REC-1's records (POC-7 adds facets for those on this endpoint).
- Saved searches (SEARCH-18), Home's figures (UI-23), a directory-wide person search, caching facet counts, a 10M-sheet run.
- New packages: none are needed (LiveCharts is already in `Scrinium.Desktop`).
- Changes to the index mapping other than slice 4's `bundle_anchor`.

## Decided during build

All six slices were built on 2026-12-23 (slice 4, the anchor sheet, was added after slice 3). Slice 4 adds a migration and a mapping field: **reset the dev stack** (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`) and regenerate the bench indexes.

**Slice 1 gate: passed, after one change the user approved in advance.**
- With choice 3 as written (Tags and Uploaded by ordered by the bundle `cardinality`), "Empty search with facet", everything (100%), distinct users, was **141 / 160 ms** QTime p50/p95 (a clean ad-hoc rerun: 151 / 165). That is above 150 ms. Per facet, alone: Tags 46, Uploaded by 36, Document type 31, File type 16, histogram 13 ms p50.
- A high-cardinality index (5,000 tags, 2,000 uploaders, also 1M sheets) was measured too (the user asked for it before the build). With bundle ordering: **259 / 286 ms**.
- Before the build the user allowed switching top-N to sheet-count ordering if measurements showed it was cheaper. **Choice 3 now orders Tags and Uploaded by by matching sheets** (OpenSearch's default `_count`, then key), each bucket still counted in bundles, plus the `include` aggregation for selected values and the caller. OpenSearch then computes bundle counts only for the top values. Only which 10 are listed can differ: a long document weighs more. The counts shown are still distinct documents.
- Official runs after the change: **109 / 115 ms** (`docs/benchmarks/facets-benchmark.md`) and **118 / 123 ms** at high cardinality (`docs/benchmarks/facets-benchmark-high-cardinality.md`). With a type, a tag and 30 days selected: 27 / 28 ms. The blank search itself: 25 / 26 ms.
- **First-sheet counting:** measured ad hoc, counting each bundle's first sheet with plain `doc_count` took 10 / 12 ms for every facet. But a bundle can hold several uploads, so that is exact only for bundle-level fields. The user chose the hybrid (2026-12-23), which is now **slice 4**: an anchor sheet for document type, tags and Routed to me, ad hoc 68 / 81 ms p95.

**Other decisions:**
- Benchmark data: uploads span 3 years ending at the fixed 2026-12-01 (`BenchProperties.UploadsEndAt`), so a seed always gives the same data. The facet query kinds use 2026-11-30 as "today". The Facet kind's count is the sum of the document type counts, which the runner checks against the generator. `--document-types`, `--tags` and `--uploaders` set the counts.
- `UploadHistogramSpan.For` with only `from`, when `from` is after today, ends on `from` instead of throwing.
- `TimeZoneParameter` keeps `ZoneOf`'s rule: a Windows id with an IANA equivalent is accepted and sent on as the IANA id. `SheetSearchRequest.TimeZoneId` (default `UTC`). UTC (`UTC`, `Etc/UTC`, blank) sends no `time_zone`, so UTC bodies are unchanged.
- The desktop leaves `tz` out when its zone is UTC (the server's default) or has no IANA id. `IanaTimeZone.IdOf` / `IsUtc` (`HealthText.IanaId` now uses it).
- `OpenSearchSearchService.BuildFilters(filters, timeZoneId)` wraps the internal `BuildKeyedFilters`, whose clauses carry a `SearchFilterKey`.
- Facets endpoint: the caller is always resolved with the uploader ids, so "Me" has its name even with 0. The empty "Routed to me" answer still lists the caller with 0 and a zero-filled histogram. `SearchEndpoints.TodayIn` (pure) gives "today" in `tz`. "No type" is last in `documentTypes`.
- The slice 3 container test builds the request as the endpoint does (`OpenSearchFacetsTests.GetFacetsAsync_RequestAsTheEndpointBuildsIt_EveryFacetAnswers`), since the container test project doesn't reference the API.
- For slice 4: Uploaded by's "Show more" uses 200, like "Show all" (decision 4). Slice 4 step 4's 50 was a slip.

**Slice 4 (anchor sheet), measured** (official runs, 1M sheets, mean bundle size 4, distinct users, everything):
- "Empty search with facet": **68 / 76 ms** QTime p50/p95, was 109 / 115 (`docs/benchmarks/facets-benchmark.md`); at high cardinality **76 / 82 ms**, was 118 / 123 (`facets-benchmark-high-cardinality.md`). Round trip about 280 ms in both (the response travels from the bench container; not QTime).
- "Facets with type, tag and 30 days": 34 / 39 ms (30 / 30 at high cardinality), was 27 / 28. Its request is unchanged (the 30 days make it fall back to `cardinality`), so this is run-to-run variance.
- The anchor applies when q is blank and every other clause is bundle-level (`SearchFilterKeys.IsBundleLevel`: document type, tags, Routed to me, document number). The document number filter got its own `SearchFilterKey`. A facet on anchors with nothing below it (the routed count) sends no sub-aggregation; `ReadBundles` reads `doc_count` when there is no `bundles` value.
- Promote and move (`SheetHierarchyService`) don't maintain the anchor yet: API-1 has the rules.

**Slice 5 (desktop):**
- "No type" is now listed last in the type filter, as in the facets answer (the chip reads "Type: Contract, No type").
- File types are one column, like Document type: two columns left too little room beside the counts ("DOCX" wrapped), seen in the live check's screenshot.
- Counts sit right-aligned beside each check box (the check box keeps the label as its content; the count is laid over its right padding), muted at 0. The accessible name includes the count ("Contract, 402 documents, document type filter").
- The histogram is `Views/Search/UploadHistogram` (LiveCharts `ColumnSeries`, no axes); a click on a column (`DataPointerDown`) runs `SelectUploadBarCommand`, which sets the Uploaded range to the bar's period. Hidden when counts are unavailable.
- When the facets request fails, the panel shows "Counts unavailable" (tooltip: the error), hides the counts and histogram, and filters keep working.
- Uploaded by: `PlannedFeatures.UploadedBy` and its planned section were removed. "Me" comes from `GET /api/me` (`SetCaller`); uploaders that drop out of the answer stay listed while selected.

**Slice 6 (live check):** the spec says "one with that type and tag"; the check gives **both** uploads the fresh tag and one the type, then ticks the tag so only the run's two documents count on a shared dev stack (the admin's earlier uploads would otherwise change "Me" and today's bar). Ticking the type then narrows the tag from 2 to 1, which tests the same thing. `HistogramPoints` (pure, tested) finds the bar for a day and the point a real click lands on.
