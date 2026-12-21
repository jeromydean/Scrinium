# SEARCH-7: Benchmark the search ACL filter at about 10M sheets

**PLAN item:** Roadmap §2 "Security & compliance", SEARCH-7 (decision D8 in `docs/ARCHITECTURE_REVIEW.md`; must finish before SEC-1/SEC-2 change the filter). **Status:** implemented 2026-12-21 (`implement SEARCH-7`); the review questions' recommendations were taken, see "Answers" at the end. **Decided 2026-12-21: variant C (tokens on every sheet)**, and containers (D7) dropped in favour of tags; see "Where the discussion stands".

**Goal:** Measure three ways of filtering search results by ACL on one Solr core with about 10M sheets. Use the same data and the same queries for all three, and report the numbers so the user can pick one and record it as a decision row.

**What is there today (checked 2026-12-21):**
- Sheets carry `bundle_id`. Each bundle has one bundle document (`doc_type:bundle`) that holds `allowed_access_tokens`. A search sends `fq=doc_type:sheet`, `fq={!join from=bundle_id to=bundle_id}allowed_access_tokens:("user_x" OR "role_y" …)` and `fq={!collapse tag=bundle field=bundle_id sort='score desc,position asc'}`, with 50 rows a page (`SolrSearchService`, `SolrQuery.BuildBundleAccessFilter`).
- The filter text contains `user_<sub>`, so no two users share a filter and the filterCache rarely helps (F4 in the review).
- Containers (D7, SEC-2) and permission levels (D6, SEC-1) don't exist yet. Nothing in the code or the schema knows about containers.
- The dev stack runs `solr:10.1` standalone. **The Podman machine has 2 GiB of memory** (16 CPUs, 100 GiB disk; the host has 32 GB). That isn't enough for a 10M-document core (question 1).
- No tool can load millions of documents. `Scrinium.DocumentGenerator` makes real files for upload, and the real upload path is far too slow for 10M sheets.

## Decisions already made (don't revisit)

- **The three variants are the ones in D8:** (A) a join to the bundle document (today), (B) container ids plus override tokens, (C) tokens copied onto every sheet. The numbers decide. The agent recommends one; **the user picks**, and only then is the decision row written.
- **About 10M sheets on one Solr core**, the same `solr:10.1` image as `docker-compose.yml`.
- **No change to production search code, the production Solr schema or the database.** Whatever the user picks gets built in SEC-1/SEC-2.
- **No new packages.**
- **Not a test project.** Like `Scrinium.Desktop.LiveCheck`, it's a console tool that `dotnet test` never runs. Its pure parts have unit tests, and the queries are checked against real Solr in a container test.

## Design

### Where it runs

- New console project **`src/Scrinium.SearchBenchmark`** (`OutputType Exe`), added to `Scrinium.slnx`. It references `Scrinium.Infrastructure` so it uses the real `SolrSchemaInitializer`, `SolrSchema` field types and `SolrQuery` builders.
- New script **`docker/search-benchmark.ps1`**. It starts a dedicated container **`scrinium-bench-solr`**: the compose Solr image, `solr-precreate scrinium-bench`, host port **8984**, named volume `scrinium-bench-solr` and `SOLR_HEAP` from `-Heap` (default `4g`). Then it runs the tool.
  - Parameters: `-Phase generate|run|all` (default `all`), `-Sheets` (default `10000000`), `-Seed` (default `7`), `-Heap`, and `-Remove`, which deletes the container and its volume and does nothing else.
  - The index survives between runs, so `generate` (slow) runs once and `run` can be repeated.
  - It stays separate from the dev stack's `scrinium-solr` container and its data, and works whether the dev stack is up or not.
  - Exit codes follow the other scripts: 0 means done, 1 means failed (including a correctness mismatch, see below), 2 means bad arguments.

### One core, all three variants

All variants live in **one core**. Every document carries every variant's fields, so the text, scoring and index layout are the same for all three. Three cores would also triple the disk (about 3 × 5 GB). The production schema is applied first (`SolrSchemaInitializer`). Then the tool adds the benchmark-only fields to this core through the Schema API:

| Variant | What's indexed | Filter sent |
|---|---|---|
| **A: join** (today) | bundle document: `allowed_access_tokens` (the bundle's effective tokens) | `{!join from=bundle_id to=bundle_id}allowed_access_tokens:(T)` |
| **B: containers** | sheet: `bench_container_id` (string); sheets of an overridden bundle also get `bench_override` (boolean true) and `bench_override_tokens` (multi-valued string) | `(bench_container_id:(C) AND -bench_override:true) OR bench_override_tokens:(T)` |
| **C: tokens on sheets** | sheet: `bench_sheet_tokens` (the bundle's effective tokens, multi-valued string) | `bench_sheet_tokens:(T)` |

*T* is the user's principal tokens. *C* is the list of containers whose ACL grants one of *T*. In production the API would read that list from PostgreSQL; here the generator computes it. Variant C uses its own field, not `allowed_access_tokens`, so that variant A's join doesn't also match sheets.

For variant B, a per-bundle **override replaces** the container's ACL (question 3).

### Synthetic data (deterministic from `-Seed`)

These defaults are assumptions; question 2 asks for real numbers.
- **Sheets:** 10,000,000. Bundle sizes are drawn from a log-normal distribution (mean about 10 sheets, 1 to 1,000), which gives about 1M bundles.
- **Containers:** 200, with sizes skewed (a few large, many small).
- **Principals:** 5,000 users, 200 departments and 50 roles. A user has 1 user token, 1 to 3 departments and 1 to 3 roles, like `AccessTokens.FromClaims` would produce.
- **Container ACLs:** each container grants 1 to 5 department or role tokens.
- **Overrides:** 5% of bundles have their own list of 1 to 3 tokens, and a third of those include a `user_` token.
- **Page text:** about 150 words a sheet, drawn from a 50,000-word synthetic vocabulary with a Zipf distribution, so the index has common and rare terms. `file_name`, `doc_number`, `position` and `uploaded_at` are filled as well. `page_text` is stored, as in production.
- The generator streams sheets to Solr in batches of 5,000 over several parallel connections, with `commitWithin` off and one hard commit at the end. It keeps only the bundles and containers in memory, not the sheets.

### Queries

**User profiles,** picked from the generated principals by what share of bundles they can see:

| Profile | Share of bundles visible |
|---|---|
| narrow | ≤ 0.5% |
| medium | about 5% |
| broad | about 50% |
| everything | 100% (an admin-like role on every container) |

**Query kinds,** with the production request shape (the doc_type filter, the ACL filter, the collapse and 50 rows), and highlighting off:
1. `q=*:*`, the empty search that lists everything (the worst case for the filter).
2. A common word (top 1% frequency).
3. A rare word (frequency around 1 in 10,000 sheets).
4. Two words joined with AND.
5. A future facet: `json.facet` over `file_ext` with `unique(bundle_id)`, with the collapse tag excluded, as `docs/ARCHITECTURE.md` "Facets" plans.

**Scenarios,** for each variant × profile × query kind:
- **Distinct users:** each request comes from a different user of the same profile, so every filter is new to the cache. This is the realistic case.
- **Same user:** 50 repeats from one user, so the filterCache warms up. This is the best case.
- **Load:** 8 parallel clients of distinct users for 60 s, giving throughput and p95.

The core is reloaded (CoreAdmin `RELOAD`) before each variant, so Solr's caches start empty. The OS page cache stays warm; the report says so. Each data point is preceded by warm-up requests, which are not counted.

**Metrics:** p50, p95 and p99 of Solr's `QTime` and of the round trip, the hit count, and requests per second under load. The report also gives the index size on disk, the generation time, and Solr heap use after each variant (from `admin/info/system`).

**Cost of an ACL change,** measured by re-indexing the affected documents with the generator (deterministic, so the same documents come out):

| Change | A | B | C |
|---|---|---|---|
| A container's ACL | all bundle documents in the container | nothing in Solr | every sheet in the container |
| One bundle's override | 1 bundle document | the bundle's sheets | the bundle's sheets |

These are measured for the median container and the largest one, and reported as documents re-indexed and seconds.

### Correctness check

For every `q=*:*` request, `numFound` (one hit per bundle after the collapse) must equal the number of bundles the generator says that user may see. All three variants must agree. A mismatch stops the run with exit code 1. A fast filter that returns the wrong documents doesn't count.

### Report

The tool writes **`docs/benchmarks/SEARCH-7.md`**: the machine (CPU, Podman memory, Solr heap), the data parameters and seed, then one table per query kind (variant × profile, with p50/p95/p99 and hits), the load results, the index size and the ACL-change costs.

The agent then adds a short summary under it: the trade-offs, a recommended variant and why. It also names what this setup doesn't show: sharding, a cold OS cache, and PostgreSQL's lookup of the container list for variant B.

### After the user picks

The agent then:
- adds the decision row to `docs/ARCHITECTURE.md` "Decisions (and why)", changing the "Principal tokens in the index" and "ACLs on the bundle" rows to match;
- sets D8's status in `docs/ARCHITECTURE_REVIEW.md`;
- updates the SEC-1/SEC-2 lines in `PLAN.md` with what they must build.

## Done when

- `Scrinium.SearchBenchmark` and its test project are in `Scrinium.slnx`, and `docker/search-benchmark.ps1` works as described. `-Remove` leaves no `scrinium-bench-solr` container or volume, and a bad `-Phase` exits with 2.
- **Unit tests** (`tests/Scrinium.SearchBenchmark.Tests`) cover:
  - the generator is deterministic: the same seed gives the same bundles, tokens and text;
  - its distributions stay within bounds: bundle sizes, override share, profiles hitting their target shares;
  - the visible-bundle count per user;
  - each variant's filter text, with tokens quoted through `SolrQuery`;
  - the override rule in variant B;
  - percentiles, including empty and single-value input;
  - the Markdown report layout.
- **A container test** (`tests/Scrinium.Containers.Tests/SearchBenchmarkTests.cs`, `[ContainerFact]`, own core) generates about 5,000 sheets and checks, for every profile, that all three variants return exactly the bundle ids the generator expects. It also checks that an override hides a bundle from a user who can see its container. `.\docker\container-tests.ps1` passes.
- **The full run is done at 10M sheets** and `docs/benchmarks/SEARCH-7.md` holds its numbers with the agent's summary and recommendation. If the machine can't hold 10M (question 1), the report gives the size that was actually run and says so, and the PLAN line stays open.
- The user has picked a variant, and the decision row, D8's status and the SEC-1/SEC-2 lines are updated. **Until the user picks, the PLAN line stays `- [ ]` with "(benchmarked, waiting for the user's pick)".**
- The Definition of done in `AGENTS.md` passes.

**Files:** `src/Scrinium.SearchBenchmark/` (new; copy the shape of `src/Scrinium.Desktop.LiveCheck`), `tests/Scrinium.SearchBenchmark.Tests/` (new), `tests/Scrinium.Containers.Tests/SearchBenchmarkTests.cs` (copy `SolrSearchTests.cs`), `docker/search-benchmark.ps1` (copy the structure of `docker/container-tests.ps1`), `docker/README.md` (a "Search benchmark" section), `Scrinium.slnx`, `docs/benchmarks/SEARCH-7.md` (written by the tool), `PLAN.md`. After the pick: `docs/ARCHITECTURE.md` and `docs/ARCHITECTURE_REVIEW.md`. That's more than the template's 5 files, but most are new, and the tool and its report are one unit.

**Out of scope:**
- Any change to `SolrSearchService`, `SolrQuery`, `SolrSchema`, the Worker, the database or the API. Building the chosen variant is SEC-1/SEC-2.
- Permission levels (D6). Only Read tokens would be indexed under every variant, so they don't change the comparison.
- SolrCloud, sharding and routing (D9). One core holding all 10M is the pessimistic case for the join, whose cost grows with the core's size.
- Measuring PostgreSQL's container-list lookup for variant B. It's one indexed query per request and is easy to cache; the report only notes it.
- Highlighting, deep paging and tuning Solr settings (caches, heap beyond `-Heap`). The `_default` configset is used as in production today. If a setting turns out to decide the result, the report says so and it becomes a follow-up item.
- Running in CI (OPS-1 is deferred).

## Review questions

1. **Memory.** The Podman machine has 2 GiB, and Solr needs about 4 GiB of heap plus room for the OS to cache a ~5 GB index. Would you raise it, from your own terminal, to 12 GiB? The commands are `podman machine stop`, `podman machine set --memory 12288`, then `podman machine start` (this restarts the dev stack's containers). The script would use `-Heap 4g`. **Recommendation:** yes. The host has 32 GB. Without it, the run tops out at roughly 1M sheets, which doesn't answer D8.
2. **Data shape.** Are the defaults right: about 10 sheets per bundle, 200 containers, 5% of bundles with overrides, 1 to 3 departments and 1 to 3 roles per user, about 150 words per page? If you know the shape of real customer data (for example, many 1-page bundles, or thousands of containers), say so; it changes the results more than anything else. **Recommendation:** keep the defaults, and make each one a tool parameter so a second run can try another shape.
3. **Override semantics for variant B.** Does a per-bundle override **replace** the container's ACL (assumed here), or **add** to it? SEC-2 decides the real rule. For the benchmark, "add" only drops the `-bench_override:true` clause and costs the same. **Recommendation:** benchmark "replace", and note that "add" performs the same.
4. **A fourth variant, a join to a container document?** Sheets would carry `container_id`, and 200 container documents would hold the tokens. The filter becomes `{!join from=container_id to=container_id}tokens:(T)`. It needs no container lookup in PostgreSQL, and a container ACL change re-indexes one document. It's cheap to add because the fields are nearly the same as B's. **Recommendation:** yes, as variant D, so SEC-2 has the full picture.
5. **Where the report lives.** `docs/benchmarks/SEARCH-7.md`, committed by you, so the decision row can link to its numbers? **Recommendation:** yes.
6. **Generation time.** Loading 10M sheets is expected to take 30 to 90 minutes, and the run phase about 30 minutes, with the machine busy throughout. Is that acceptable, run in the background by the agent? **Recommendation:** yes. The script prints progress and a time estimate.

## Answers (2026-12-21)

The user said "implement SEARCH-7" without answering the questions one by one, so the recommendations were taken, with these changes:

1. **Memory:** no change needed. The Podman machine runs in WSL, where `podman machine set --memory` is refused ("changing memory not supported for WSL machines") and the `2GiB` that `podman machine list` shows is ignored. WSL gives the machine half the host's memory: `podman machine ssh free -m` shows 15.8 GB. Heap stays `4g`. To change it: `memory=` under `[wsl2]` in `%UserProfile%\.wslconfig`, then `wsl --shutdown` (in `docker/README.md`).
2. **Data shape:** the defaults, each a tool option.
3. **Overrides:** replace.
4. **Variant D** (join to a container document) added.
5. **Report:** `docs/benchmarks/SEARCH-7.md`. Everything after its "End of the generated part" line is kept when the tool rewrites the file.
6. **Run time:** run in the background by the agent. Measured at 200k sheets, loading went at about 25,000 sheets a second; the 60-second load tests take most of the run phase.

**Variants E and F, added at the user's request** ("if there is another way you think would work feel free to test it"). A to D can't share cached filters between users, because each filter includes the user's own `user_` token. E and F use C's and B's fields, but each group token (E) or container and override group token (F) is its own `filter(...)` clause, which Solr caches separately and every user with that group shares. Only the user token is matched per request, and the whole filter is sent with `{!cache=false}` so that unique per-user filters don't push the shared clauses out of the filter cache. They need no index change, so they run on the same core.

**Searches are sent as form POSTs**, not GETs: F's list of up to 200 cached container clauses goes past Jetty's URL limit (414). Production B or F would need POST too.

## Where the discussion stands (2026-12-21, for the next session)

- **Results:** `docs/benchmarks/SEARCH-7.md` (numbers, then the hand-written Summary: terms, findings, recommendation, limits). Raw output: `docs/benchmarks/SEARCH-7-run.log`.
- **Terms:** the user adopted the definitions in the report's Summary ("Terms": sheet, bundle, bundle document, container, container document, override). Use them as written.
- **The user is undecided** and wants to revisit the choice in a later session. The agent recommended D if SEC-2 adopts containers, otherwise C. No decision row is written yet.
- **What the user asked about along the way:** whether the most efficient filter was being tested (hence E and F); that the comparison is really sheet level (C, E) vs bundle level (A) vs container level (B, D, F); and whether 5M sheets would do (not needed: 10M loads in under 5 minutes; the run phase's load tests take the time).
- **The 200k smoke run gave a different-looking ranking** (all variants within a few ms, F already the worst for broad users). At 10M, A's fixed ~300 ms join cost shows up; only the 10M numbers count.
- **Open questions worth settling before the pick:** Will SEC-2 really have containers, and roughly how many? How often do container ACLs change? What do real bundles look like (sheets per bundle)? A different shape can be measured with the tool's options (`docker/README.md` "Search benchmark"); the 10M index is kept in the stopped `scrinium-bench-solr` container, so `-Phase run` needs no reload, but a new shape needs `-Phase all`.
- **The user's answers to the open questions (2026-12-21, second session):**
  - *Containers:* probably not the main tool. Customers would rather use free-form tags (LATER-1), with workflows they define: adding a tag value ADDs given ACL entries, and removing a tag moves the bundle on through the workflow.
  - *How often ACLs change:* per bundle, and often, once tags drive workflows (a tag added triggers an ACL change).
  - *Sheets per bundle:* about 1 to 10 on average, with outliers of several hundred.
  - *Performance check of these answers:* fine for C. Risks to design around: tag-to-ACL rules that apply retroactively (a bulk re-index, run as a batched job), many tokens per user (the `field:("a" OR ...)` filter hits Solr's 1,024-clause limit; tags must grant to groups, not mint a token per tag), and smaller bundles (more bundles per sheet count make SEARCH-8, the slow empty search and facet for broad users, worse; unmeasured, `--mean-bundle-size 4` would show it). The agent asked questions about containers; the user's answers:
    1. *Default access at upload:* system options. An upload may name default tags; without any, a system default tag sets the default ACLs.
    2. *Bulk changes:* tag rules are never retroactive. They run only on events the customer picks (e.g. `TagAdded`, `TagRemoved`).
    3. *Ownership:* none exclusive. A bundle has many tags, and several departments work on it at once (admin plus several groups).
    4. *Retention:* driven by tags too, ideally defined by the customer through workflows.
    5. *Removing access:* allowed but not the normal flow, e.g. a tag that restricts a bundle to a specially licensed group.
    6. *Who may tag:* the user's ACLs decide who may add tags and user-defined metadata; some roles are read-only.
    - *Outcome:* tags plus event-driven rules cover what containers would have done; the user leans to dropping containers (D7).
  - *Consequence:* ACL changes are per bundle and additive, not per container, so D's advantage (a container edit is one document) mostly goes away. A per-bundle change costs the same under C and D (re-index that bundle's sheets, typically 1 to 10). The report's own rule "no containers, then C" applies. This questions D7 (containers, decided 2026-12-20), and retention per container (D15, RET-1) depends on D7; the user has to settle that.
- **After the pick:** see "After the user picks" above, then move SEARCH-7 to `docs/HISTORY.md`. SEARCH-8 (slow empty search for broad users) and ISSUE-12 (a flaky outbox test) came out of this run.
