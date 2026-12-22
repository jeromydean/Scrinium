# SEARCH-9: Search box syntax through Solr's edismax parser

**PLAN item:** Roadmap §5 "Search", SEARCH-9. **Status:** implemented 2026-12-21 except the benchmark (see "As built"). Approved by the user 2026-12-21: open question 1 → separate item UI-15; question 2 → 64 words.

**Goal:** The search box text goes to Solr's edismax parser instead of being escaped word by word, so users get `OR`, `-word` / `NOT word`, `"exact phrase"`, `word*` and parentheses. Today `invoice OR receipt` looks for the three words `invoice`, `or` and `receipt`.

**Decisions already made (don't revisit):**
- **Edismax, not our own parser** (the user, 2026-12-21). This replaces the "Search input" decision in `docs/ARCHITECTURE.md` ("raw Solr syntax from users is never passed through; field syntax comes later through our own parser"), already updated. Reasons:
  - edismax is built for user-typed queries
  - it treats broken syntax as plain text instead of failing
  - its `uf` allowlist and field aliases (`f.author.qf=file_author`) give the later field syntax without a parser of our own
  - we don't maintain a parser

  Cost accepted: users learn Solr's syntax (mostly shared with other Lucene-based engines; see ARCH-4).
- **The user's text only goes into `q`, with `defType=edismax`.** Our own clauses (access, filters, collapse) stay in `fq` as today, so nothing typed in `q` can widen what a user sees.
- **Parameters, fixed in code:**

  | Parameter | Value | Why |
  |---|---|---|
  | `defType` | `edismax` | |
  | `qf` | the 7 `SearchFields` (no boosts yet) | the fields a word may match |
  | `uf` | `-*` | no field syntax (`author:doe`, `_query_`) yet; a later item allowlists fields with aliases |
  | `q.op` | `AND` | every word is required unless `OR` is used, as today |
  | `lowercaseOperators` | `false` | `or`, `and`, `not` stay searchable words; only uppercase are operators |
  | `tie` | `0.1` | a word found in several fields scores a little higher |

- **Parser switching is blocked by Solr itself:** since Solr 7.2, `{!lucene}` or `{!join ...}` at the start of `q` is not parsed when `defType` is edismax. A container test proves it on Solr 10.1 (below). No pre-processing of the text in our code.
- **Matching changes from "whole query within one field" to "each word in any field".** `acme invoice` now also finds a document with `acme` in the file name and `invoice` in the page text. The old rule was a side effect of the query builder, not a decision.
- **Grouping follows Lucene:** `acme invoice OR receipt` is not `acme AND (invoice OR receipt)`. Lucene's rules make `invoice` and `receipt` optional next to a required `acme`. Users group with parentheses: `acme (invoice OR receipt)`. The `q` description in the API says so; a container test records both forms.
- **Document number:** when the whole query is one whole number from 1 to `long.MaxValue` (today's rule), `doc_number` is added to `qf` for that request. It is not in `qf` otherwise, so a word never hits a numeric field.
- **Blank query:** unchanged: `q=*:*` with the standard parser and no edismax parameters, and no highlighting.
- **Term limit:** at most **64 whitespace-separated words** in `q`. More gives `400` with `"q can have at most 64 words."`, checked in `SearchRequestParser` next to the 500-character check. Reason: each word becomes one clause per `qf` field (7–8), and Solr's total clause limit (`maxBooleanClauses`, 1024) counts them all.
- **Expensive forms are allowed for now:** leading wildcards (`*voice`), fuzzy (`word~`), and whatever else edismax accepts. Every user is a signed-in employee and the client gives up after 10 s. Measuring and limiting them is a follow-up item (SEARCH-10), not this task.
- **One place builds the main query:** a new `SolrMainQuery.Build(string? userQuery)` returns the `q` string and its extra parameters (`defType`, `qf`, ...). `SolrSearchService` and the search benchmark call it, and `BuildFieldsQueryWithNumber` is removed. `BuildFieldQuery` / `BuildFieldsQuery` stay for the `fileName` and `author` filters, which keep their escaped plain-words behavior.
- **Snippets:** unchanged parameters (unified highlighter on `page_text`). The highlighter uses the edismax query, so OR branches, phrases and prefixes are marked; excluded words are not.

**Done when:**
- `SolrMainQuery.Build`, tested in `SolrMainQueryTests` (exact parameters):
  - words → `defType`, `qf`, `uf`, `q.op`, `lowercaseOperators`, `tie`, and `q` as typed
  - one whole number → `doc_number` added to `qf`
  - a number with other words, `0`, a negative number or an overflow → no `doc_number`
  - blank or null → `*:*` and no extra parameters
- `SolrSearchServiceTests` (`RecordingHttpMessageHandler`): the select URL carries the edismax parameters and the typed text in `q`, escaped as a URL parameter only. The filters, collapse and highlighting are unchanged.
- `SearchRequestParserTests`: 64 words accepted, 65 rejected with the message above.
- **Container tests** in `SolrSearchTests` (own core, own token, one behavior per test, real Solr 10.1):
  - `invoice OR receipt` finds both documents
  - `invoice receipt` finds only the document with both words
  - `acme -draft` hides the document with `draft` in its page text and the one with `draft` only in its file name
  - `"due date"` matches "due date" and not "date due"
  - `inv*` finds "invoices"
  - `acme (invoice OR receipt)` requires `acme`; `acme invoice OR receipt` records Lucene's behavior (a test named for what it shows)
  - `acme invoice` finds a document with `acme` in the file name and `invoice` in the page text
  - `or` (lowercase) is a word: it matches a document containing "or"
  - **safety:**
    - `{!lucene}*:*` finds nothing extra (it is searched as text)
    - `_query_:"{!lucene}*:*"` finds nothing extra
    - `access_tokens:*` doesn't widen results: a document the token can't see stays hidden
  - broken syntax (`"unclosed`, `invoice OR`, `(acme`) returns results, not an error
  - the snippet marks the OR match
  - one whole number finds the document by number
- The API's OpenAPI description of `q` lists the syntax, the parentheses advice and the 64-word limit.
- **Benchmark:** with the existing 10M index (`.\docker\search-benchmark.ps1`, container `scrinium-bench-solr`), the plain one- and two-word queries before and after, in `docs/benchmarks/SEARCH-9.md`. A slowdown above 20% at the median is reported to the user before finishing; it doesn't block on its own.
- `docs/ARCHITECTURE.md`: the "Search input" decision is already updated; check it still matches what was built, and name `SolrMainQuery`.
- PLAN.md: add SEARCH-10 (measure and, if needed, limit leading wildcards and fuzzy terms on the 10M index) as a new `- [ ]` item.
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1` (Solr is touched).

**Files:**
- `src/Scrinium.Infrastructure/Search/Solr/SolrMainQuery.cs` (new)
- `SolrQuery.cs` (remove `BuildFieldsQueryWithNumber`), `SolrSearchService.cs`
- `src/Scrinium.API/Endpoints/SearchRequestParser.cs`, `SearchEndpoints.cs` (the `q` description)
- `src/Scrinium.SearchBenchmark/Queries/BenchRequests.cs`
- tests:
  - `tests/Scrinium.Infrastructure.Tests/SolrMainQueryTests.cs` (new)
  - `SolrQueryTests.cs` (remove the `BuildFieldsQueryWithNumber` tests, which move to `SolrMainQueryTests`)
  - `SolrSearchServiceTests.cs`
  - the API's `SearchRequestParserTests`
  - `tests/Scrinium.Containers.Tests/SolrSearchTests.cs`
- `docs/benchmarks/SEARCH-9.md` (new), `docs/ARCHITECTURE.md`, `PLAN.md`

Copy `SolrSearchService`/`SolrSearchServiceTests` for the HTTP part and `SolrSearchTests` for the container tests.

**Out of scope:**
- field syntax (`uf` allowlist, aliases)
- field boosts and other relevance tuning
- limiting expensive forms (SEARCH-10)
- syntax in the `fileName`/`author` filters
- Solr schema changes
- new packages
- desktop changes (the box already sends the text as typed; a syntax hint is open question 1)

**Answers (the user, 2026-12-21):** a desktop syntax hint is a separate item (UI-15); 64 words is enough.

## As built (2026-12-21)

- `SolrMainQuery.Build(userQuery)` (record: `Query` + `Parameters`) builds `q` and the edismax parameters; `SolrSearchService` and `BenchRequests` use it; `SolrQuery.BuildFieldsQueryWithNumber` and its tests are gone (moved to `SolrMainQueryTests`). The edismax parameters come before the highlighting ones in the URL.
- `SearchRequestParser.MaxQueryWords` = 64 (`SearchEndpoints.MaxQueryWords`); the endpoint's OpenAPI description is `SearchEndpoints.Description`.
- **What real Solr 10.1 does** (container tests in `SolrSearchTests`):
  - as the spec expected: OR, both words required, `-word`/`NOT word` across page text and file name, phrases, `inv*`, parentheses, words in different fields, lowercase `or` as a word, the snippet marking the OR match, the document number, unclosed quotes and unbalanced parentheses
  - `{!lucene}*:*`, `_query_:"{!lucene}*:*"` and `allowed_access_tokens:*` find nothing (searched as text)
  - **a common English word** (`the invoice`) still finds the page text, though `page_text` drops stopwords and the file name fields don't: the feared dismax stopword problem doesn't happen here (`SearchSheetsAsync_CommonEnglishWordInTheQuery_StillFindsThePageText`)
  - **differences from the spec, recorded as tests:**
    - `*:*` matches everything the user may see, like a blank search (`SearchSheetsAsync_MatchAllSyntax_FindsEverythingTheUserMaySeeLikeABlankSearch`). The access filter still applies.
    - a dangling operator (`invoice OR`, `AND acme`) matches nothing instead of being searched as text (`SearchSheetsAsync_DanglingOperator_FindsNothing`). Follow-up SEARCH-11.
    - `acme invoice OR receipt` finds `acme memo` too (`SearchSheetsAsync_OrWithoutParentheses_MakesBothSidesOptionalNextToTheRequiredWord`), as the spec predicted
- **Benchmark: not done.** The bench index (container and volume `scrinium-bench-solr`, 10M sheets) no longer existed when this task started. `search-benchmark.ps1 -Phase run` created a new, empty container and volume and stopped with "The core holds no generated data". The container is stopped; the empty volume is still there. To finish: `.\docker\search-benchmark.ps1 -Phase generate` (about 17 GiB on disk), then compare variant C before and after with `-Phase run -NoBuild -- --variants C --load-seconds 0 --report <file>`. Run "before" from a `git archive` of the commit before SEARCH-9, so `docs/benchmarks/SEARCH-7.md` isn't overwritten.
