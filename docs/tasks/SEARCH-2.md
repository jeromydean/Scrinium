# SEARCH-2: Search fields, metadata filters, one hit per bundle, snippets

**PLAN item:** Roadmap §2 "Security & search", SEARCH-2. **Status:** done 2026-12-20 (implemented on the user's "implement SEARCH-2"; rewritten 2026-12-19 from the search and metadata discussion; see "Search and metadata model" in `docs/ARCHITECTURE.md`). **Needs first:** DOC-2, ING-4, SEARCH-3.

**Goal:** Every sheet's Solr document carries the bundle's document number, its own upload facts, and its source file's name and metadata. `GET /api/search` matches words in page text, file name and text metadata, filters by structured metadata, returns **one hit per bundle** (its best-matching sheet) with a highlighted text snippet, and is shaped so that Carvana-style facet counts can be added later without rework. It also fixes the original bug: `q=invoice` now finds `Invoice.pdf`.

**Decisions already made (don't revisit):**

*Fields and analyzers*
- **New field type `text_filename`** (added through `SolrSchema.RequiredFieldTypes`, SEARCH-3's mechanism): `solr.TextField`, the same analyzer for index and query: `solr.PatternTokenizerFactory` with pattern `[\s._\-()\[\]]+`, then `solr.LowerCaseFilterFactory`, then `solr.ASCIIFoldingFilterFactory`. So `Invoice_2024-03.pdf` → `invoice`, `2024`, `03`, `pdf`.
- **`page_text` becomes `text_en`** (the `_default` configset's English type: stop words, possessives, Porter stemming). English only for now; making the language configurable is a later item. The type change needs SEARCH-3's rebuild.
- **The fields of every sheet document** (root and child) are listed below. Existing fields: `id`, `doc_type`, `root_id`, `is_root`, `sequence_number`, `source_file_id`, `source_index`, plus `allowed_access_tokens` on roots only, unchanged. New or changed:

  | Field | Type | Value |
  |---|---|---|
  | `doc_number` | `plong` | the bundle's document number, now on **every** sheet (DOC-2 had it on roots only) |
  | `uploaded_at` | `pdate` | `Sheet.UploadedAt`, if set |
  | `uploaded_by` | `string` | `Sheet.UploadedBy`, if set |
  | `page_text` | `text_en` | as before (now `text_en`) |
  | `file_name` | `text_filename` | the source file's `FileName` (a conversion's is the original's) |
  | `file_ext` | `string` | lowercase extension without the dot, from `FileName`; absent if none |
  | `content_type` | `string` | the **original's** content type |
  | `file_size` | `plong` | the original's `SizeBytes` |
  | `file_title`, `file_author`, `file_subject` | `text_general` | from the well-known keys `title`, `author`, `subject` (first value) |
  | `file_keywords` | `text_general`, multi-valued | every `keyword` value |
  | `file_created`, `file_modified` | `pdate` | from `created`, `modified`, if they parse as ISO 8601 UTC; otherwise left out (the pair still goes into `file_meta`) |
  | `file_creator_app` | `string` | from `creator_app` |
  | `file_meta` | `string`, multi-valued | **every** pair as `key=value` (well-known ones included) |
  | `file_meta_text` | `text_general`, multi-valued | every pair's value, for word search |

- **Copying file metadata onto every sheet is intended.** It's extracted once and never changes, so duplication costs disk only, and it lets filters (and later facets) work on the documents that are returned. A bundle can mix pages from several files; each sheet carries its own file's values.
- **The document number on every sheet stays correct without extra messages.** A sheet's bundle changes only through promote, demote or append, and each of those already re-indexes that sheet. No "re-index the bundle" message type is needed for it.
- **Reserved, not created:** `sheet_meta`/`sheet_meta_text` (user key/value metadata on sheets, LATER-4) and `tags`/`tags_text` (bundle tags, LATER-1). `text_source` (text layer vs OCR) waits for ING-3.
- **Key/value encoding is built once and is generic:** `MetadataPairs.Encode(key, value)` → `key=value`, and `MetadataPairs.TryParse("key=value", out key, out value)` (split at the first `=`; the key must pass ING-4's `MetadataKey.IsValid`). `SolrQuery.BuildPairFilter(field, pairs)` builds `field:("k=v1" OR "k=v2")` with `SolrQuery.Quote`. LATER-4 reuses all of this for `sheet_meta`.
- **The root-join filter becomes generic:** `SolrQuery.BuildRootJoinFilter(string field, IEnumerable<string> values)`. `BuildRootAccessFilter` uses it with `allowed_access_tokens`; LATER-1 will use it for tags (they stay on the root document only).

*Indexing*
- **The indexing handler assembles everything:** `SheetIndexingHandler` loads the sheet, its root (for a child, for the document number), the source file (following `ConvertedFromId` to the original for metadata, content type and size), and the original's metadata rows (`ISourceFileRepository.GetMetadataAsync`). It passes a `SheetIndexEntry` (Core record: `Sheet`, `long? DocumentNumber`, `SourceFile OriginalFile`, `IReadOnlyList<MetadataEntry> Metadata`) to `ISearchService.IndexSheetAsync(SheetIndexEntry, ct)`. If the source file is missing, it throws (the message is retried, then skipped as today).
- **Mapping is pure:** `SolrSheetDocument.From(SheetIndexEntry)` (Infrastructure) returns the field dictionary, and is tested without HTTP. It strips U+E000 and U+E001 from `page_text` (the highlight markers, below).
- The Worker registers `ISourceFileRepository` (it doesn't today).

*Query*
- **Words:** each whitespace-separated word must match within one field (existing `BuildFieldsQuery`, no edismax) among `page_text`, `file_name`, `file_title`, `file_author`, `file_subject`, `file_keywords`, `file_meta_text`. If the whole query is a single whole number from 1 to `long.MaxValue`, `OR doc_number:<n>` is added, so typing `10423` finds document 10423. A blank query stays `*:*`.
- **Structured filters** (all optional; different parameters are ANDed; a repeated parameter ORs its values; each becomes one `fq`):

  | Parameter | Repeatable | Filter |
  |---|---|---|
  | `documentNumber` | yes | `doc_number:(n1 OR n2)` |
  | `contentType` | yes | `content_type:("a" OR "b")` |
  | `fileName` | no | every word in `file_name` |
  | `author` | no | every word in `file_author` |
  | `createdFrom`, `createdTo` | no | `file_created:[from TO to]` |
  | `uploadedFrom`, `uploadedTo` | no | `uploaded_at:[from TO to]` |
  | `uploadedBy` | yes | `uploaded_by:("a" OR "b")` |
  | `fileMeta` | yes | `file_meta:("k=v" OR ...)`; a value without a valid `key=` part → 400 |

  Dates are `yyyy-MM-dd` (UTC days). `From` is inclusive from 00:00:00Z. `To` is inclusive to the end of that day (`[2024-01-01T00:00:00Z TO 2024-01-31T00:00:00Z+1DAY}`, built with Solr date math, not by hand). Only one side may be given (`*` for the other). `from` after `to` → 400.
- **Every filter is tagged** with its parameter name (`{!tag=contentType}content_type:(...)`), so a future facet can exclude its own filter (`facet.field={!ex=contentType}content_type`). That's how Carvana-style counts keep showing the other options.
- **Limits** (400 when exceeded): at most 20 values per repeatable parameter, each value at most 200 characters; `fileName`/`author` at most 200 characters; `documentNumber` must be a whole number from 1 to `long.MaxValue`.
- **One hit per bundle:** `fq={!collapse tag=bundle field=root_id sort='score desc,sequence_number asc'}`. Each bundle is represented by its best-scoring matching sheet, and the lowest page wins a tie, so a blank query shows the root. `numFound` is then the number of **bundles**, and `total` and paging (`offset`/`limit`, unchanged limits) count bundles. The main sort becomes `score desc,root_id asc`. The collapse filter is tagged `bundle` so a future facet request can exclude it and count over all matching sheets.
- **Future facets** (not built here, recorded so nobody redesigns the above) use the JSON Facet API with `domain: { excludeTags: ["bundle", <own filter tag>] }` and count **distinct bundles** per value with `unique(root_id)`. That's exact on one core, and it counts a bundle in a value's bucket when *any* of its matching sheets has the value, not just the one representing it.
- **Snippets:** for a non-blank query, highlight `page_text` with the unified highlighter: `hl=true&hl.method=unified&hl.fl=page_text&hl.snippets=1&hl.fragsize=160`, with `hl.tag.pre` = U+E000 and `hl.tag.post` = U+E001. Private-use characters are stripped at index time, so they can't occur in text. `SearchSnippet.Parse(string)` (pure) turns the result into parts. A hit whose match isn't in `page_text` (e.g. only in `file_name`) has no snippet.
- **The access check is unchanged:** `doc_type:sheet` plus the root-join access filter; no tokens → empty result without calling Solr.
- **The root lookup request is removed.** Every field a hit needs is on the hit's own document now.

*API and client*
- **`ISearchService.SearchSheetsAsync(SheetSearchRequest request, IEnumerable<string> tokens, CancellationToken ct = default)`**. `SheetSearchRequest` (Core record) holds `Query`, `Offset`, `Limit` and `SheetSearchFilters` (Core record: the parameters above, already parsed and typed). Parsing and validating query parameters is pure (`SearchRequestParser` in the API, returning the request or an error message), so it's tested without HTTP.
- **Hit shape** (`SheetSearchHit` / `SearchHitResponse` / client `SearchHit`):
  ```json
  { "sheetId": "<guid>", "rootId": "<guid>", "sequenceNumber": 0, "documentNumber": 10423,
    "fileName": "Invoice_2024-03.pdf", "contentType": "application/pdf", "uploadedAt": "2026-12-19T10:00:00+00:00",
    "snippet": [ { "text": "…the ", "match": false }, { "text": "invoice", "match": true }, { "text": " total of…", "match": false } ] }
  ```
  `snippet` is `null` when there is none. The response wrapper (`total`, `offset`, `limit`, `hits`) is unchanged; `total` now counts bundles.
- **Client:** `ScriniumApiClient.SearchAsync` takes the filters (a client `SearchFilters` record), so UI-9 can build filter controls. `SearchResultItem`'s `Detail` becomes `Page <n> · <fileName>`; the title stays `Document <n>` (DOC-2). Snippets reach the client model but aren't drawn until UI-9.

**Done when:**
- `SolrSchema`: `RequiredFieldTypes` has `text_filename`; `RequiredFields` has the fields above, with `page_text` as `text_en`. Run SEARCH-3's rebuild on the dev core. `EnsureSchemaAsync` on a fresh core creates everything.
- `SolrSheetDocument.From`, `MetadataPairs`, `SearchSnippet`, `SolrQuery` additions (`BuildPairFilter`, `BuildRootJoinFilter`, date-range and tagged-filter builders, `BuildSelectUrl` support for the extra parameters: highlight parameters as a list of name/value pairs, all URL-encoded), `SheetIndexEntry`, `SheetSearchRequest`, `SheetSearchFilters`, `SearchRequestParser`.
- `SheetIndexingHandler` builds the entry; `SolrSearchService` indexes it and searches as described (collapse, sort, highlighting, tagged filters, number match).
- `SearchEndpoints` accepts the new parameters through `SearchRequestParser` and returns the new hit shape. The client DTOs, `ScriniumApiClient` and `SearchResultItem` are updated.
- Tests (new or updated):
  - `SolrSheetDocumentTests`:
    - root and child fields
    - a conversion uses the original's metadata, content type and size
    - a bad date is left out of `file_created` but kept in `file_meta`
    - keywords are multi-valued
    - private-use characters are stripped
    - a sheet without text has no `page_text`
    - `file_ext` from names with zero, one or two dots
  - `MetadataPairsTests`: encode/parse, a value containing `=`, an invalid key, missing `=`.
  - `SearchSnippetTests`: no markers, several matches, a marker at the start or end, an empty string.
  - `SolrQueryTests`:
    - `BuildPairFilter` and `BuildRootJoinFilter` escaping
    - the access filter is unchanged through the generic join
    - date ranges with one or both sides
    - tagged filters
    - the number clause added only for a whole-number query
  - `SolrSearchServiceTests` (`RecordingHttpMessageHandler`):
    - the query covers the seven fields
    - collapse with sort and tag
    - main sort `score desc,root_id asc`
    - highlight parameters only for a non-blank query
    - each filter becomes one tagged `fq`
    - hits read number, file name, content type, upload time and snippet
    - no second request
    - no tokens → no call
  - `SheetIndexingHandlerTests`: loads the root for a child; follows `ConvertedFromId`; a missing source file throws.
  - `SearchRequestParserTests` (theory per parameter): valid values, repeats, each 400 case (bad date, `from` after `to`, bad `fileMeta`, too many values, too long, bad number).
  - `SearchEndpointTests`: filters reach the service; the hit shape (plain GUID strings, `snippet` parts, `null` snippet); 400 cases go through the parser.
  - `ScriniumApiClientTests`: filters become query parameters (escaped with `Uri.EscapeDataString`); the new hit shape is parsed.
  - `SearchResultItem` tests: the `Detail` text.
- **Live check** (dev stack, after SEARCH-3's rebuild): `docker/e2e-smoke.ps1` uploads its file (named `scrinium-e2e-<guid>-smoke.pdf`) and checks:
  - `q=<runId>` returns **one** hit (the bundle) with the bundle's `documentNumber`, `fileName`, and a snippet whose matched part is the run id.
  - `q=smoke` finds the bundle through `file_name`. The synthetic page text holds `…-smoke.pdf.` as one token in `text_en`, so only the new analyzer can match it: this is the SEARCH-2 bug fixed, proven live.
  - `q=<documentNumber>` and `documentNumber=<n>` each return the bundle.
  - `contentType=application/pdf`, `fileMeta=synthetic=true`, `author=synthetic` and `uploadedFrom=<today>` each keep the bundle; `uploadedTo=2000-01-01` and `fileMeta=synthetic=false` each drop it.
  - `createdFrom=2026-01-01&createdTo=2026-01-01` keeps it (the mock's fixed date).
  - A 400 for `createdFrom=2026-13-01`.
  - The UI live check (`.\docker\ui-live-check.ps1`) still passes; look at the screenshots.
- `INGESTION.md` §8 items 4–6 (search documents, query, filter) and the `docs/ARCHITECTURE.md` glossary (`doc_number`, `file_*`, `file_meta`, `text_filename`, "one hit per bundle") describe the result. In the ARCHITECTURE "Search and metadata model" section, change the status of what this task built from planned to done.
- Definition of done in AGENTS.md passes.

**Files:** `src/Scrinium.Core/Models/` (`SheetIndexEntry.cs`, `SheetSearchRequest.cs`, `SheetSearchFilters.cs`, `SheetSearchHit.cs`, `SearchSnippetPart.cs`), `src/Scrinium.Core/Interfaces/ISearchService.cs`, `src/Scrinium.Core/Ingestion/MetadataPairs.cs`; `src/Scrinium.Infrastructure/Search/Solr/` (`SolrSchema.cs`, `SolrQuery.cs`, `SolrSearchService.cs`, `SolrSheetDocument.cs`, `SearchSnippet.cs`); `src/Scrinium.Worker/Handlers/SheetIndexingHandler.cs`, `src/Scrinium.Worker/Program.cs`; `src/Scrinium.API/Endpoints/` (`SearchEndpoints.cs`, `SearchRequestParser.cs`, `SearchHitResponse.cs`, `SnippetPartResponse.cs`); `src/Scrinium.Client/` (`Api/SearchHit.cs`, `Api/SearchFilters.cs`, `ScriniumApiClient.cs`, `ViewModels/SearchResultItem.cs`, `ViewModels/SearchViewModel.cs` call site); matching tests; `docker/e2e-smoke.ps1`; `INGESTION.md`; `docs/ARCHITECTURE.md`. Copy `SolrSearchService`/`SolrSearchServiceTests` (fake HTTP), `UploadValidator`/`UploadValidatorTests` (pure parser) and `SheetIndexingHandler`/`SheetIndexingHandlerTests`.

**Out of scope:** facet counts and the facet API (later, on the tags above); field syntax typed into the search box (`author:doe`, later: it needs its own parser mapping friendly names to this allowlist, and raw Solr syntax is never passed through); result-row UI, thumbnails in results and filter controls (UI-9); user sheet metadata (LATER-4); tags (LATER-1); `text_source` (ING-3); configurable stemming language; edismax or cross-field word matching; cursor paging; sharding; new packages.