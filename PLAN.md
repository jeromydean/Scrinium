# Scrinium plan

Read **Current focus** at the start of every task, then only the item your task touches. Finished items move to [docs/HISTORY.md](docs/HISTORY.md). Terms, request flow and design decisions (with reasons) are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md); ingestion rules are in [INGESTION.md](INGESTION.md).

**"Implement <ID>"** (e.g. `implement DOC-1`) means: find the item below. If it links a spec in `docs/tasks/`, that spec is your task (goal, done when, files, out of scope). If it has no spec, write `docs/tasks/<ID>.md` from [docs/TASK_TEMPLATE.md](docs/TASK_TEMPLATE.md), then **stop and ask the user to review it** before writing code. Items marked *(user)* are done by the user, not an agent.

## Current focus

_Overwrite this block at the end of every task (max 15 lines). Don't append._

- **Updated:** 2026-12-16
- **Goal:** Make the system runnable end to end locally.
- **Last done:** Third rendition: single-page PDF viewing copy per page (`RenditionKind.Page`); viewer decision (bundled pdf.js in MIT `Avalonia.Controls.WebView`) recorded in ARCHITECTURE.md. Before that, DOC-1..DOC-5: flat `Sheets` table (root = `ParentSheetId` NULL, seq 0; children seq 1..), `SourceFiles` (upload stored once; `ConvertedFromId` for PDF conversions), renditions keyed by page, ACLs on root sheets only, Solr root join. Old `Bundle`/`Document` types removed.
- **Next:** DB-1 -> AUTH-1 -> E2E-1.
- **Blockers:** None. Packages for DB-1 and AUTH-1 are installed in `Scrinium.API`; `Microsoft.Bcl.Cryptography` is pinned to 10.0.16 (JwtBearer pulls in vulnerable 10.0.2, NU1903). Run `dotnet tool restore` for `dotnet-ef`.
- **Key files:** `INGESTION.md` §3–8, `src/Scrinium.Core/Models/Sheet.cs`, `SourceFile.cs`, `src/Scrinium.Infrastructure/Services/DocumentIngestionService.cs`, `SheetHierarchyService.cs`.
- **Watch out:** "Bundle" is not a table: it is a root sheet + its children; `bundleId` parameters take a root sheet id. Only roots have ACL rows. Every upload returns 403 until AUTH-1. `MockDocumentSplitter` fakes two pages per upload.

## Non-goals (don't build these)

- Workflow automation (Elsa) until the roadmap's "Later" section.
- Native mobile clients. Clients are Avalonia desktop and WASM only.

## Roadmap (open items, highest priority first)

### 1. Runnable locally
- [ ] **DB-1** EF migrations. `Microsoft.EntityFrameworkCore.Design` is in `Scrinium.API` (the startup project) and `dotnet-ef` 10.0.16 is a local tool in `dotnet-tools.json`: run `dotnet tool restore`, then `dotnet dotnet-ef ...` with `--project src/Scrinium.Infrastructure --startup-project src/Scrinium.API`.
  **Done when:** `dotnet ef database update` creates every table on a fresh `.\docker\up.ps1` database, and a test asserts the model has no pending changes.
- [ ] **AUTH-1** JWT bearer authentication in the API (`Microsoft.AspNetCore.Authentication.JwtBearer` is installed in `Scrinium.API`, with `Microsoft.Bcl.Cryptography` pinned to 10.0.16 for NU1903): Authority `http://localhost:8180/realms/scrinium`, Audience `scrinium-api`, `RequireHttpsMetadata = false` in Development only.
  **Done when:** an upload with a `get-dev-token.ps1` token succeeds and writes ACL rows `user_<sub>`, `role_user`, `dept_engineering`; an upload without a token returns 401; tests cover both.
- [ ] **E2E-1** End-to-end smoke test: `.\docker\up.ps1`, run API + Worker, upload a file, confirm it is searchable. Needs everything above.
  **Done when:** after an upload as `devuser`, Solr returns its sheets for `devuser`'s tokens and nothing for an unrelated token, and the outbox has no unprocessed messages.

### 2. Security & search
- [ ] **SEARCH-1** Search API endpoint (nothing calls `ISearchService.Search*` yet).
- [ ] **API-1** Bundle browsing endpoints with ACL checks (check the root sheet's ACL for any sheet), plus promote/demote endpoints calling `ISheetHierarchyService`. (The old unmapped `BundleEndpoints` were removed.)
- [ ] **SOLR-1** Explicit Solr schema (currently schemaless guessing): `allowed_access_tokens` multi-valued string, `id`/`root_id`/`source_file_id` string (the `{!join from=id to=root_id}` filter needs matching types), `is_root` boolean, `sequence_number`/`source_index` int. If Solr is ever sharded, route documents by `root_id` so the join keeps working.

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
- [ ] **ISSUE-7** Concurrent appends to the same bundle can both read the same next `SequenceNumber`. Add a unique index on (`ParentSheetId`, `SequenceNumber`) or lock the root row, once DB-1 exists (promote's renumbering must then avoid transient duplicates).
- [ ] **ISSUE-8** Two uploads of the same new file at the same moment can both store it (the `ContentHash` index is not unique). Harmless but wasteful; decide whether to make it unique for originals.
