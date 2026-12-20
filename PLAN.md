# Scrinium plan

Read **Current focus** at the start of every task, then only the item your task touches. Finished items move to [docs/HISTORY.md](docs/HISTORY.md). Terms, request flow and design decisions (with reasons) are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md); ingestion rules are in [INGESTION.md](INGESTION.md).

**"Implement <ID>"** (e.g. `implement DOC-1`) means: find the item below. If it links a spec in `docs/tasks/`, that spec is your task (goal, done when, files, out of scope). If it has no spec, write `docs/tasks/<ID>.md` from [docs/TASK_TEMPLATE.md](docs/TASK_TEMPLATE.md), then **stop and ask the user to review it** before writing code. Items marked *(user)* are done by the user, not an agent.

## Current focus

_Overwrite this block at the end of every task (max 15 lines). Don't append._

- **Updated:** 2026-12-20
- **Goal:** Searchable metadata and document numbers, then a usable desktop client (see "Search and metadata model" in `docs/ARCHITECTURE.md`).
- **Last done:** UI-9 (verified live): result rows show the matching sheet's thumbnail, `Document <n>`, "Page n · file · Uploaded d MMM yyyy", a highlighted snippet (`SnippetTextBlock`) and an accessible name; a "Filters" panel (`SearchFiltersViewModel`) sets file name, author, document numbers, file types and upload/creation dates, applied on Search/Enter. UI live check passes 4/4 (new `result-row`).
- **Next:** API-1 needs a spec. SEARCH-4 (facets) needs a spec. ING-5 (Tika) needs a spec. Follow-ups from UI-9: UI-10, UI-11, SEARCH-6.
- **Blockers:** `Microsoft.Bcl.Cryptography` pinned to 10.0.16 (NU1903).
- **Dev stack:** Podman, not Docker (AGENTS.md). `.\docker\up.ps1` now applies pending EF migrations (stop the API/Worker first, or `-SkipMigrations`). Live checks: `up.ps1`, API and Worker as background tasks (`dotnet run --no-build`), then `.\docker\e2e-smoke.ps1` and `.\docker\ui-live-check.ps1`; stop the API/Worker afterwards.
- **Key files:** `src/Scrinium.Client/ViewModels/` (`SearchViewModel`, `SearchFiltersViewModel`, `SearchResultItem`), `src/Scrinium.Desktop/Views/` (`MainWindow.axaml`, `SnippetTextBlock`), `src/Scrinium.Desktop.LiveCheck/Checks/ResultRowCheck.cs`, `src/Scrinium.Infrastructure/Search/Solr/`, `src/Scrinium.API/Endpoints/SearchRequestParser.cs`.
- **Watch out:** Search returns one hit per bundle, so tests and live checks count bundles, not sheets. Filter dates are local days but the server compares UTC days (SEARCH-6), so the live check filters "uploaded from yesterday". The date pickers show the OS date format while the rows use English text. A schema change needs `rebuild-search-index` with the Worker stopped. `--blame-hang-timeout` doesn't stop hung xUnit v3 tests (ISSUE-10): run tests with a time limit.

## Non-goals (don't build these)

- Workflow automation (Elsa) until the roadmap's "Later" section.
- Native mobile clients. Clients are Avalonia desktop and WASM only.

## Roadmap (open items, highest priority first)

### 1. Desktop client (first usable version)
Reprioritized 2026-12-17 with the user: a client to use the system as an end user comes first, so later server work can follow what using it shows. Each step needs a spec in `docs/tasks/` reviewed before code.
- [ ] **UI-10** Load result thumbnails only for rows on screen (virtualization-aware), so a long scrolled result list doesn't keep every image in memory (UI-9 loads every loaded row's thumbnail and keeps it).
- [ ] **UI-11** An "Uploaded by" search filter: needs the user's own subject from the ID token ("Uploaded by me"), or a server lookup from names to subjects. Needs a spec.
- [ ] **UI-8** *(maybe; decide after everything else is built)* Keep the desktop session across restarts. Needs a package decision (`System.Security.Cryptography.ProtectedData` for DPAPI, not pre-approved; libsecret on Linux) and a choice between storing the normal refresh token, which lives only as long as the Keycloak session (2 h idle), and `offline_access` tokens, which last for weeks.

### 2. Security & search
- [ ] **SEARCH-4** Facet counts and filtering in the Carvana style (multi-select facets that keep showing the other options' counts). Approach is already decided in `docs/ARCHITECTURE.md` "Search and metadata model" (JSON Facet API over all matching sheets, collapse and own filter excluded, `unique(root_id)` counts). Needs SEARCH-2; needs a spec.
- [ ] **SEARCH-6** Date filters by the user's local day: send the time zone (or UTC bounds) so `uploadedFrom`/`uploadedTo` match the day the desktop result row shows. Today the server compares the UTC day. Needs a spec.
- [ ] **SEARCH-5** Make the page-text language configurable (SEARCH-2 fixes it to English, `text_en`). Needs a spec.
- [ ] **API-1** Promote/demote endpoints calling `ISheetHierarchyService`, checking the root sheet's ACL. (Bundle browsing endpoints were done in ASM-1.)

### 3. Ingestion & storage
- [ ] **ING-1** Real splitter to replace `MockDocumentSplitter` (registered in the API): count the pages/frames of PDF, TIFF, JPEG, PNG; per page render a thumbnail and preview image and the single-page PDF viewing copy (PDF page cut out; image frame wrapped losslessly, JPEG as-is). Needs PDF/imaging libraries (license and package approval). (VIEW-1's assets were checked in WebView2 before it, with synthetic fixtures.)
- [ ] **CONV-1** Accept office and text formats through Gotenberg (scope agreed with the user 2026-12-19): word processing **DOC, DOCX, RTF, ODT, TXT**; spreadsheets **XLS, XLSX, ODS**; presentations **PPT, PPTX, ODP**. **Not in scope:** CSV (no signature; wide tables, huge PDFs: maybe later); macro-enabled DOCM/XLSM/PPTM (rejected explicitly); HTML and Markdown (Gotenberg's Chromium route; HTML can fetch remote resources, so it needs its own design); email EML/MSG (attachments make one upload several documents, so it's its own item); other image types (BMP, GIF, WebP, HEIC belong to ING-1's image path). **For the spec:** (1) validation by signature is weaker. OOXML (DOCX/XLSX/PPTX) and ODF are ZIP files (`PK..`), told apart by `[Content_Types].xml` or the `mimetype` entry. DOC/XLS/PPT share the OLE2 signature `D0 CF 11 E0` with Outlook `.msg`. RTF starts with `{\rtf`. TXT has no signature: require the `.txt` extension and `text/plain`, valid UTF-8 (or UTF-16 with a BOM), and no NUL bytes. Check the signature family plus agreement of extension and declared type, then let the conversion decide: a failed conversion rejects the upload with a clear error. (2) Gotenberg picks its converter from the file extension, so send the original name's extension. (3) Password-protected files are rejected with a clear message. (4) Spreadsheet layout options (landscape, one page per sheet; print areas decide pages) are a spec decision. (5) A conversion time limit, plus the existing 50 MB cap. Every format is stored with `PageCount` NULL plus a PDF conversion (`SourceFile.CreateConversion`) that sheets point at. **Converter: Gotenberg** (decided with the user 2026-12-19; decision row "Gotenberg for format conversion" in ARCHITECTURE.md). Add it to `docker-compose.yml` (pinned version), call it from the API over HTTP with a typed `HttpClient`, and add its notices to `third-party/`. Why the earlier prototype dropped it is unknown; watch for it. Expect LibreOffice's DOCX/XLSX layout to differ from Word's (fonts, page breaks; XLSX print areas decide the pages). Gotenberg's ExifTool metadata endpoint could add to ING-5's Tika extractor for formats Tika covers poorly. XPS/OXPS are not part of CONV-1 (moved to LATER-5 with the user, 2026-12-19).
- [ ] **ASM-2** Endpoints, checking the root sheet's ACL: a whole-bundle PDF built by joining the page renditions in order; a download of a source file's original (follow `ConvertedFromId`). (The sheet list and rendition endpoints moved to ASM-1.)
- [ ] **RENDER-1** Re-render a missing rendition (thumbnail, preview or page) on request; renditions are a cache keyed by `RenditionKeys`.
- [ ] **ING-2** Metadata management via PostgreSQL (date, correspondent, document type; INGESTION.md §5). Must choose bundle level vs special keys of LATER-4's sheet metadata (see `docs/ARCHITECTURE.md` "Search and metadata model").
- [ ] **ING-5** Real file metadata and text-layer extraction with Apache Tika (decision row "Apache Tika for metadata and text extraction" in `docs/ARCHITECTURE.md`): replace `MockFileMetadataExtractor` with a Tika-backed `IFileMetadataExtractor` (`tika-server` in `docker-compose.yml`, pinned version; typed `HttpClient`; notices in `third-party/`). Map Tika keys to `FileMetadataKeys` (`dc:title`→`title`, `dc:creator`→`author`, `dc:subject`/`meta:keyword`→`keyword`, `dcterms:created`/`modified`, `xmp:CreatorTool`→`creator_app`), turn `:` into `.` for the rest, and extend `FileMetadataPolicy` to drop `geo.*` (today `geo:lat` would normalize to `geolat` and slip through). Also get each page's existing text from Tika to fill `PageTexts` for files with a text layer (feeds ING-3's `text_source`). Office originals (CONV-1) are read directly, not their conversion. Needs a spec; start with a spike on real sample files comparing Tika with Gotenberg's ExifTool endpoint.
- [ ] **ING-3** OCR in the ingestion pipeline (only pages without a text layer once ING-5 extracts existing text). Also record where each page's text came from (text layer vs OCR) and index it as `text_source` (reserved by SEARCH-2).

### 4. Testing & DevOps
- [ ] **TEST-1** API endpoint tests (needs `Microsoft.AspNetCore.Mvc.Testing`, needs approval).
- [ ] **TEST-2** Container-based integration tests (e.g. Testcontainers) for repositories, `SolrSearchService` and `SeaweedFSStorageService` against real services (package needs approval).
- [ ] **OPS-1** CI/CD pipeline.
- [ ] **OPS-2** Ship an SBOM (CycloneDX or SPDX) with every release of the API, Worker and Desktop, generated during publish. Must also list the vendored pdf.js files, which aren't in the NuGet graph. Tool needs approval (e.g. Microsoft `sbom-tool` / `Microsoft.Sbom.Targets`, or the CycloneDX .NET tool). Builds on OPS-1; can automate part of LIC-3. Asked for by the user 2026-12-18.

### 6. Later
- [ ] **LATER-1** Document tagging & organization. Leaning bundle level, to drive workflows (LATER-2). Decisions so far and open points (shared tags, root document only, outbox events, permissions, promote/demote rules) are in `docs/ARCHITECTURE.md` "Search and metadata model".
- [ ] **LATER-4** User-entered key/value metadata on **sheets** (UI or other means; repeatable keys such as `randomkey=x`, `randomkey=y`), searchable and faceted as `sheet_meta`/`sheet_meta_text`. Storage and indexing already decided in `docs/ARCHITECTURE.md` "Search and metadata model"; open: free keys vs vocabulary, typed values.
- [ ] **LATER-2** Workflow automation (Elsa Workflows): user-defined rules triggered by metadata/tag changes.
- [ ] **LATER-3** WebAssembly (WASM) deployment.
- [ ] **LATER-5** *(maybe)* Accept XPS and OXPS. LibreOffice (inside Gotenberg) can't read them. **Candidate: `xpstopdf` from libgxps** (LGPL-2.1+, run as a separate program, so no linking concerns; add it to `third-party/`), which avoids GhostXPS and MuPDF (both AGPL). Gotenberg can't call extra programs through its HTTP API (only through a custom Go module in our own build), so `xpstopdf` would run either in a small sidecar container with an HTTP endpoint of our own, or in a custom image `FROM gotenberg/gotenberg` with `libgxps-utils` plus a custom module. First test real XPS and OpenXPS samples: libgxps's OpenXPS support and layout fidelity need checking. If built, XPS and OXPS are stored like DOCX: the original plus a PDF conversion that sheets point at, one path for every converted format. Needs `UploadValidator` to accept the types, and a decision row in ARCHITECTURE.md.

## Open issues & follow-ups
- [ ] **ISSUE-1** Swagger UI not yet opened in a browser since the Swashbuckle 10.3.1 upgrade.
- [ ] **ISSUE-2** `AddOpenApi()` is registered but `MapOpenApi()` is never called. Map it or remove the registration (Swashbuckle already serves the document).
- [ ] **ISSUE-3** No delete flow yet, so nothing produces `SheetRemoved`. When built: deleting a child closes the gap in its bundle; deleting a root needs a rule for its children; delete a source file's blob and renditions only when no sheet points at it (the FK enforces this); remove a deleted root's ACL rows.
- [ ] **ISSUE-4** Outbox messages that hit `MaxAttempts` are skipped silently (only logged). Add a dead-letter view or alert.
- [ ] **ISSUE-5** Use `TimeProvider` in models (`DateTime.UtcNow` today) and an `IIdGenerator` instead of `Identity.New()` (AGENTS.md boundary rules).
- [ ] **ISSUE-10** `dotnet test --blame-hang-timeout 2m` did not stop a deadlocked xUnit v3 test (UI-3, 2026-12-17): `dotnet test` and the test exe kept running for over 8 minutes until stopped by hand. Find out whether the VSTest blame collector works with xUnit v3's in-process runner, or use xUnit's own timeout (e.g. `[Fact(Timeout = ...)]` on async tests, or a `xunit.runner.json` setting).
- [ ] **ISSUE-6** Optional: move the SQLite repository tests (`OutboxRepositoryTests`, `SheetRepositoryTests`, `SourceFileRepositoryTests`) to `Scrinium.Infrastructure.Tests` (would need the SQLite package there too, which needs approval).
- [ ] **ISSUE-8** Two uploads of the same new file at the same moment can both store it (the `ContentHash` index is not unique). Harmless but wasteful; decide whether to make it unique for originals.
- [ ] **ISSUE-9** With the unique (`ParentSheetId`, `SequenceNumber`) index, two concurrent appends to one bundle no longer duplicate a position: the second fails with `DbUpdateException` and the upload errors. Decide whether ingestion/demote should retry with a fresh sequence number or lock the root row.
- [ ] **LIC-3** Keep `third-party/` current: versions float (`10.*`), so recheck on every package change and before releases; add an automated license/notice check to CI with OPS-1.
