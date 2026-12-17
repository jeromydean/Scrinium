# Scrinium plan

Read **Current focus** at the start of every task, then only the item your task touches. Finished items move to [docs/HISTORY.md](docs/HISTORY.md). Terms, request flow and design decisions (with reasons) are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md); ingestion rules are in [INGESTION.md](INGESTION.md).

**"Implement <ID>"** (e.g. `implement DOC-1`) means: find the item below. If it links a spec in `docs/tasks/`, that spec is your task (goal, done when, files, out of scope). If it has no spec, write `docs/tasks/<ID>.md` from [docs/TASK_TEMPLATE.md](docs/TASK_TEMPLATE.md), then **stop and ask the user to review it** before writing code. Items marked *(user)* are done by the user, not an agent.

## Current focus

_Overwrite this block at the end of every task (max 15 lines). Don't append._

- **Updated:** 2026-12-17
- **Goal:** Search API usable by clients; next is bundle browsing or the name tokenizer.
- **Last done:** SEARCH-1: `GET /api/search?q=&offset=&limit=` (`SearchEndpoints`). Searches the root's `name` (not `_text_`: the core has no copy fields), pages with a stable sort, returns `total` and hits with plain GUID strings plus `rootName` (children's root names come from one extra Solr lookup per page). Verified live: `docker/e2e-smoke.ps1` passes, including the new search checks.
- **Next:** TEXT-1 (page text per sheet, searchable; spec `docs/tasks/TEXT-1.md` is ready). Also open: SEARCH-2 (name tokenizer), API-1.
- **Blockers:** None. `Microsoft.Bcl.Cryptography` pinned to 10.0.16 (NU1903).
- **Key files:** `src/Scrinium.API/Endpoints/SearchEndpoints.cs`, `src/Scrinium.Infrastructure/Search/Solr/SolrSearchService.cs`, `SolrQuery.cs`, `docker/e2e-smoke.ps1`, `docs/tasks/SEARCH-1.md`.
- **Watch out:** A word search returns root sheets only (only roots have a `name`); a blank `q` lists every visible sheet. `offset` max 10000, `limit` max 100. `ScriniumApiFactory.Search` is a shared mock: `Reset()` it per test. Smoke test needs `.\docker\up.ps1`, migrations, and API + Worker running (`dotnet run --project src\Scrinium.API --launch-profile http`, `dotnet run --project src\Scrinium.Worker`). If Solr has guessed fields, clear the core (see docs/HISTORY.md, E2E-1/SOLR-1). Migrations: `dotnet dotnet-ef database update --project src/Scrinium.Infrastructure --startup-project src/Scrinium.API --connection "<DefaultConnection from docker/README.md>"`.

## Non-goals (don't build these)

- Workflow automation (Elsa) until the roadmap's "Later" section.
- Native mobile clients. Clients are Avalonia desktop and WASM only.

## Roadmap (open items, highest priority first)

### 2. Security & search
- [ ] **TEXT-1** Page text on every sheet: `PageTexts` table keyed by page, `Sheet.PageText`, Solr `page_text`, synthetic text from `MockDocumentSplitter` until OCR, and search matches it (TEXT-2 folded in). Spec: [docs/tasks/TEXT-1.md](docs/tasks/TEXT-1.md) (ready).
- [ ] **SEARCH-2** Name search misses words before a file extension: Solr's standard tokenizer keeps `invoice.pdf` as one word, so `q=invoice` doesn't match `Invoice.pdf` (found while verifying SEARCH-1). Needs a decision on the `name` analyzer (e.g. a field type that also splits on `.`, or indexing the name without its extension). Changes `SolrSchema`, so the existing `name` field must be replaced and the core re-indexed.
- [ ] **API-1** Bundle browsing endpoints with ACL checks (check the root sheet's ACL for any sheet), plus promote/demote endpoints calling `ISheetHierarchyService`. (The old unmapped `BundleEndpoints` were removed.)

### 3. Ingestion & storage
- [ ] **ING-1** Real splitter to replace `MockDocumentSplitter` (registered in the API): count the pages/frames of PDF, TIFF, JPEG, PNG; per page render a thumbnail and preview image and the single-page PDF viewing copy (PDF page cut out; image frame wrapped losslessly, JPEG as-is). Needs PDF/imaging libraries (license and package approval).
- [ ] **CONV-1** Accept DOCX, XLSX and OXPS. OXPS has pages (sheets point at the original); DOCX/XLSX are stored with `PageCount` NULL plus a PDF conversion (`SourceFile.CreateConversion`) that sheets point at. Needs a converter decision (Gotenberg is ruled out without a new decision in ARCHITECTURE.md).
- [ ] **ASM-1** Endpoints, all checking the root sheet's ACL: a bundle's ordered sheet list with each sheet's page rendition (what the viewer flips through); a whole-bundle PDF built by joining the page renditions in order; a download of a source file's original (follow `ConvertedFromId`).
- [ ] **RENDER-1** Re-render a missing rendition (thumbnail, preview or page) on request; renditions are a cache keyed by `RenditionKeys`.
- [ ] **ING-2** Metadata management via PostgreSQL (date, correspondent, document type; INGESTION.md §5).
- [ ] **ING-3** OCR in the ingestion pipeline.

### 4. Testing & DevOps
- [ ] **TEST-1** API endpoint tests (needs `Microsoft.AspNetCore.Mvc.Testing`, needs approval).
- [ ] **TEST-2** Container-based integration tests (e.g. Testcontainers) for repositories, `SolrSearchService` and `SeaweedFSStorageService` against real services (package needs approval).
- [ ] **OPS-1** CI/CD pipeline.

### 5. Desktop client
- [ ] **UI-1** Basic file browsing.
- [ ] **UI-2** Full-text search.
- [ ] **UI-3** Page viewer: bundled pdf.js inside `Avalonia.Controls.WebView` (MIT; Avalonia 11.4+ only, no Accelerate packages). Flip through a bundle by loading each sheet's page rendition in order (root, then children by `SequenceNumber`), prefetching the next few. Verify on Windows (WebView2) and Linux (WebKitGTK 4.1, libsoup 3) early, before building the rest of the UI on it.
- [ ] **UI-4** Sign-in through the `scrinium-desktop` Keycloak client (Authorization Code + PKCE, loopback redirect).
- [ ] **UI-5** Headless UI integration tests (`Avalonia.Headless.XUnit`; needs approval) once the client has enough UI to test: drive views and view models without a window, inside `dotnet test` and CI.

### 6. Later
- [ ] **LATER-1** Document tagging & organization.
- [ ] **LATER-2** Workflow automation (Elsa Workflows): user-defined rules triggered by metadata/tag changes.
- [ ] **LATER-3** WebAssembly (WASM) deployment.

## Open issues & follow-ups
- [ ] **ISSUE-1** Swagger UI not yet opened in a browser since the Swashbuckle 10.3.1 upgrade.
- [ ] **ISSUE-2** `AddOpenApi()` is registered but `MapOpenApi()` is never called. Map it or remove the registration (Swashbuckle already serves the document).
- [ ] **ISSUE-3** No delete flow yet, so nothing produces `SheetRemoved`. When built: deleting a child closes the gap in its bundle; deleting a root needs a rule for its children; delete a source file's blob and renditions only when no sheet points at it (the FK enforces this); remove a deleted root's ACL rows.
- [ ] **ISSUE-4** Outbox messages that hit `MaxAttempts` are skipped silently (only logged). Add a dead-letter view or alert.
- [ ] **ISSUE-5** Use `TimeProvider` in models (`DateTime.UtcNow` today) and an `IIdGenerator` instead of `Identity.New()` (AGENTS.md boundary rules).
- [ ] **ISSUE-6** Optional: move the SQLite repository tests (`OutboxRepositoryTests`, `SheetRepositoryTests`, `SourceFileRepositoryTests`) to `Scrinium.Infrastructure.Tests` (would need the SQLite package there too, which needs approval).
- [ ] **ISSUE-8** Two uploads of the same new file at the same moment can both store it (the `ContentHash` index is not unique). Harmless but wasteful; decide whether to make it unique for originals.
- [ ] **ISSUE-9** With the unique (`ParentSheetId`, `SequenceNumber`) index, two concurrent appends to one bundle no longer duplicate a position: the second fails with `DbUpdateException` and the upload errors. Decide whether ingestion/demote should retry with a fresh sequence number or lock the root row.
