# SEARCH-3: Rebuild the Solr index from PostgreSQL

**PLAN item:** Roadmap §2 "Security & search", SEARCH-3. **Status:** done (written 2026-12-19; approved by the user and implemented 2026-12-20).

**Goal:** One command empties the Solr core, brings its schema to exactly what the code requires (replacing fields whose type changed and deleting retired ones), and queues every sheet for re-indexing through the outbox. This is the procedure the "Explicit Solr fields" decision in `docs/ARCHITECTURE.md` refers to ("clear the core and re-index from PostgreSQL"), and SEARCH-2 needs it to change field types.

**Decisions already made (don't revisit):**
- **A Worker command, not an API endpoint:** `dotnet run --project src/Scrinium.Worker -- rebuild-search-index` runs the rebuild and exits with code 0 (success) or 1 (failure, message on stderr). Without the argument the Worker runs as today. Nothing over HTTP can wipe the index.
- **Run it with the normal Worker stopped.** The command doesn't coordinate with a running Worker; `docker/README.md` and the command's startup line say so. (A zero-downtime rebuild into a second core behind an alias is out of scope; see "Out of scope".)
- **Steps, in order:**
  1. Delete every document (`{"delete":{"query":"*:*"}}`, commit). Solr drops fully deleted segments on commit, so the core holds no field data afterwards.
  2. Make the schema match `SolrSchema`. Add missing field types and fields. **Replace** a field (or field type) whose definition differs (`replace-field` / `replace-field-type`). **Delete** the fields listed in `SolrSchema.RetiredFields` (starts with `name`, retired by DOC-2) when present. The plan is computed by a pure method, `SolrSchema.PlanRebuild(existingFields, existingFieldTypes)`, which returns the add/replace/delete lists, and sent in one Schema API request. Solr's predefined fields (`id`, `_version_`, `_root_`, `_nest_path_`, `_text_`, dynamic fields) are never touched.
  3. Queue a `SheetIndexed` outbox message for every sheet, in batches of 1,000 per transaction, through a new `IOutboxRepository.AddSheetIndexMessagesForAllSheetsAsync(int batchSize, CancellationToken)` (or an equivalent bulk method), and return the count.
  4. Print `Rebuild queued <n> sheets. Start the Worker to index them.`
- **The normal start keeps failing closed.** `SolrSchemaInitializer.EnsureSchemaAsync` still only adds what's missing and still throws on a conflict. Its message now names the command: "... Run `dotnet run --project src/Scrinium.Worker -- rebuild-search-index` with the Worker stopped."
- **Field types are part of the schema model from now on:** `SolrSchema` gets `RequiredFieldTypes` (empty in this task; SEARCH-2 adds `text_filename`) and `SolrFieldTypeDefinition` (name, class, and the analyzer as JSON-serializable data). `EnsureSchemaAsync` adds missing types before fields. This task only builds the mechanism.
- **Search is incomplete while the Worker catches up.** That's acceptable for dev and early production; the README says so.

**Done when:**
- `Scrinium.Worker` recognizes `rebuild-search-index` (pure argument parsing in a small `WorkerCommand` class, tested) and runs `SearchIndexRebuilder` (Infrastructure, constructor-injected: `ISearchSchemaInitializer`, `IOutboxRepository`, logger) instead of the host.
- `ISearchSchemaInitializer` gets `ResetAsync(CancellationToken)` (steps 1 and 2); `SolrSchemaInitializer` implements it.
- `SolrSchema.RetiredFields`, `RequiredFieldTypes`, `PlanRebuild`; `SolrFieldTypeDefinition`.
- The outbox repository's bulk method.
- Tests:
  - `SolrSchemaTests.PlanRebuild_*`: missing → add; different type or multi-valuedness → replace; retired present → delete; retired absent → nothing; predefined fields untouched; field types first.
  - `SolrSchemaInitializerTests.ResetAsync_*` (`RecordingHttpMessageHandler`): posts delete-all with commit first, then one schema request with the planned commands; a Solr error propagates.
  - `SolrSchemaInitializerTests.EnsureSchemaAsync_Conflict_*`: the message names the command; missing field types are added before fields.
  - `OutboxRepositoryTests`: the bulk method queues one `SheetIndexed` message per sheet across several batches (SQLite).
  - `SearchIndexRebuilderTests` (Moq): reset, then queue; returns the count; reset failure → nothing queued.
  - `WorkerCommandTests`: no args → run; `rebuild-search-index` → rebuild; anything else → error with usage.
- **Live check:** against the dev stack (with DOC-2 done, so `name` is retired), stop the Worker, run the command, and check:
  - the core's `/schema/fields` has no `name`
  - `select?q=*:*&rows=0` gives 0
  - the outbox has one new message per sheet
  - after starting the Worker, `numFound` equals the number of `Sheets` rows
  - `docker/e2e-smoke.ps1` passes
- `docker/README.md` documents the command and when to use it. In `docs/ARCHITECTURE.md`, the "Explicit Solr fields" decision row names the command, and the Worker component line mentions it.
- Definition of done in AGENTS.md passes.

**Files:** `src/Scrinium.Worker/Program.cs`, `WorkerCommand.cs` (new); `src/Scrinium.Core/Interfaces/ISearchSchemaInitializer.cs`, `IOutboxRepository.cs`; `src/Scrinium.Infrastructure/Search/Solr/SolrSchema.cs`, `SolrSchemaInitializer.cs`, `SolrFieldTypeDefinition.cs` (new); `src/Scrinium.Infrastructure/Search/SearchIndexRebuilder.cs` (new); `src/Scrinium.Infrastructure/Persistence/Repositories/OutboxRepository.cs`; matching tests; `docker/README.md`; `docs/ARCHITECTURE.md`. Copy `SolrSchemaInitializer`/`SolrSchemaInitializerTests` for the HTTP part and `OutboxDispatcher`/`OutboxDispatcherTests` for the Moq-tested service.

**Out of scope:** new fields or field types (SEARCH-2); zero-downtime rebuilds (a second core plus a collection alias, or re-indexing into a fresh core and swapping, a later OPS item if production needs it); rebuilding only part of the index; an HTTP trigger; scheduling; new packages.