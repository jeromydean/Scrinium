# Scrinium plan

Read **Current focus** at the start of every task, then only the item your task touches. Finished items move to [docs/HISTORY.md](docs/HISTORY.md). Terms, request flow and design decisions (with reasons) are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md); ingestion rules are in [INGESTION.md](INGESTION.md).

**"Implement <ID>"** (e.g. `implement DOC-1`) means: find the item below. If it links a spec in `docs/tasks/`, that spec is your task (goal, done when, files, out of scope). If it has no spec, write `docs/tasks/<ID>.md` from [docs/TASK_TEMPLATE.md](docs/TASK_TEMPLATE.md), then **stop and ask the user to review it** before writing code. Items marked *(user)* are done by the user, not an agent.

## Current focus

_Overwrite this block at the end of every task (max 15 lines). Don't append._

- **Updated:** 2026-12-18
- **Goal:** A desktop client to use Scrinium as an end user (roadmap §1, reprioritized with the user).
- **Last done:** License audit (2026-12-18, uncommitted): `third-party/README.md` + `third-party/licenses/` (34 files), copied into API/Worker/Desktop output (`ThirdPartyLicensesTests`). No copyleft in NuGet. LIC-2 closed (logo is the user's own work). OPS-2 (SBOM) added.
- **Next:** LIC-1: write `docs/tasks/LIC-1.md` recommending deleting the Liberation fonts (see the item: pdf.js never loads them here), get the user's OK, then implement. Then API-1 (needs a spec). New or upgraded packages: update `third-party/` (README "Updating").
- **Blockers:** None. `Microsoft.Bcl.Cryptography` pinned to 10.0.16 (NU1903).
- **Dev stack:** Podman, not Docker (AGENTS.md). Live checks: `.\docker\up.ps1`, API and Worker as background tasks (`dotnet run --no-build`), then `.\docker\ui-live-check.ps1`; stop the API/Worker afterwards. A realm imported before UI-6 needs the new session lifetimes (docker/README.md; `kcadm.sh update realms/scrinium -s ssoSessionIdleTimeout=7200 -s ssoSessionMaxLifespan=36000` works without re-importing).
- **Key files:** `src/Scrinium.Client/Authentication/` (`AuthenticationService`, `OidcTokenClient`, `InMemoryTokenStore`), `src/Scrinium.Desktop.LiveCheck/` (`Program.Checks`, `LiveSession`, `Checks/SessionRenewalCheck`), `src/Scrinium.Desktop/Viewer/`.
- **Watch out:** a refresh must use the client that issued the token (the live check uses `scrinium-dev`, the app `scrinium-desktop`). `CA1001` is on: no `SemaphoreSlim` fields without `IDisposable`. Headless runs can't start WebView2. Don't dispose `HeadlessUnitTestSession` in the live check (it hangs). `FakeTimeProvider.AutoAdvanceAmount` doesn't fire `Task.Delay` timers. `--blame-hang-timeout` doesn't stop hung xUnit v3 tests (ISSUE-10): run tests with a time limit.

## Non-goals (don't build these)

- Workflow automation (Elsa) until the roadmap's "Later" section.
- Native mobile clients. Clients are Avalonia desktop and WASM only.

## Roadmap (open items, highest priority first)

### 1. Desktop client (first usable version)
Reprioritized 2026-12-17 with the user: a client to use the system as an end user comes first, so later server work can follow what using it shows. Each step needs a spec in `docs/tasks/` reviewed before code.
- [ ] **UI-7** Check the page viewer (UI-3) on Linux: WebKitGTK 4.1 and libsoup 3. Open a smoke-test upload from the results, flip pages, resize. In particular, check that pdf.js still loads from `blob:` URLs and runs its worker code on the page's thread there. Deferred by the user, 2026-12-17.
- [ ] **VIEW-1** Give the viewer pdf.js's optional assets (`web/wasm`, `web/standard_fonts`, `web/cmaps` of the same release, about 4 MB). Without them, JPX/JBIG2 images (common in scans) may not draw, and CJK text without embedded fonts may be wrong. They can't be fetched from the `file://` page, so they need pdf.js's factory options (`WasmFactory`, `StandardFontDataFactory`, `CMapReaderFactory`) fed by the app. Found in UI-3. Matters once ING-1 stores real pages. Spec: [docs/tasks/VIEW-1.md](docs/tasks/VIEW-1.md). (implemented, unverified): served on demand through one `BinaryDataFactory` (pdf.js 6.5 has no separate factories); run in Node against the real pdf.js with synthetic JPX, CJK and Symbol PDFs (all passed); checking it in WebView2 waits for ING-1 (user's choice, 2026-12-18).
- [ ] **UI-8** *(maybe; decide after everything else is built)* Keep the desktop session across restarts. Needs a package decision (`System.Security.Cryptography.ProtectedData` for DPAPI, not pre-approved; libsecret on Linux) and a choice between storing the normal refresh token, which lives only as long as the Keycloak session (2 h idle), and `offline_access` tokens, which last for weeks.

### 2. Security & search
- [ ] **SEARCH-2** Name search misses words before a file extension: Solr's standard tokenizer keeps `invoice.pdf` as one word, so `q=invoice` doesn't match `Invoice.pdf` (found while verifying SEARCH-1). Needs a decision on the `name` analyzer (e.g. a field type that also splits on `.`, or indexing the name without its extension). Changes `SolrSchema`, so the existing `name` field must be replaced and the core re-indexed.
- [ ] **API-1** Promote/demote endpoints calling `ISheetHierarchyService`, checking the root sheet's ACL. (Bundle browsing endpoints were done in ASM-1.)

### 3. Ingestion & storage
- [ ] **ING-1** Real splitter to replace `MockDocumentSplitter` (registered in the API): count the pages/frames of PDF, TIFF, JPEG, PNG; per page render a thumbnail and preview image and the single-page PDF viewing copy (PDF page cut out; image frame wrapped losslessly, JPEG as-is). Needs PDF/imaging libraries (license and package approval). Its live verification also checks VIEW-1: upload synthetic PDFs with a JPX image, a JBIG2 image and non-embedded CJK text, and see them drawn in the viewer on Windows.
- [ ] **CONV-1** Accept DOCX, XLSX and OXPS. OXPS has pages (sheets point at the original); DOCX/XLSX are stored with `PageCount` NULL plus a PDF conversion (`SourceFile.CreateConversion`) that sheets point at. Needs a converter decision (Gotenberg is ruled out without a new decision in ARCHITECTURE.md).
- [ ] **ASM-2** Endpoints, checking the root sheet's ACL: a whole-bundle PDF built by joining the page renditions in order; a download of a source file's original (follow `ConvertedFromId`). (The sheet list and rendition endpoints moved to ASM-1.)
- [ ] **RENDER-1** Re-render a missing rendition (thumbnail, preview or page) on request; renditions are a cache keyed by `RenditionKeys`.
- [ ] **ING-2** Metadata management via PostgreSQL (date, correspondent, document type; INGESTION.md §5).
- [ ] **ING-3** OCR in the ingestion pipeline.

### 4. Testing & DevOps
- [ ] **TEST-1** API endpoint tests (needs `Microsoft.AspNetCore.Mvc.Testing`, needs approval).
- [ ] **TEST-2** Container-based integration tests (e.g. Testcontainers) for repositories, `SolrSearchService` and `SeaweedFSStorageService` against real services (package needs approval).
- [ ] **OPS-1** CI/CD pipeline.
- [ ] **OPS-2** Ship an SBOM (CycloneDX or SPDX) with every release of the API, Worker and Desktop, generated during publish. Must also list the vendored pdf.js files, which aren't in the NuGet graph. Tool needs approval (e.g. Microsoft `sbom-tool` / `Microsoft.Sbom.Targets`, or the CycloneDX .NET tool). Builds on OPS-1; can automate part of LIC-3. Asked for by the user 2026-12-18.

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
- [ ] **ISSUE-10** `dotnet test --blame-hang-timeout 2m` did not stop a deadlocked xUnit v3 test (UI-3, 2026-12-17): `dotnet test` and the test exe kept running for over 8 minutes until stopped by hand. Find out whether the VSTest blame collector works with xUnit v3's in-process runner, or use xUnit's own timeout (e.g. `[Fact(Timeout = ...)]` on async tests, or a `xunit.runner.json` setting).
- [ ] **ISSUE-6** Optional: move the SQLite repository tests (`OutboxRepositoryTests`, `SheetRepositoryTests`, `SourceFileRepositoryTests`) to `Scrinium.Infrastructure.Tests` (would need the SQLite package there too, which needs approval).
- [ ] **ISSUE-8** Two uploads of the same new file at the same moment can both store it (the `ContentHash` index is not unique). Harmless but wasteful; decide whether to make it unique for originals.
- [ ] **ISSUE-9** With the unique (`ParentSheetId`, `SequenceNumber`) index, two concurrent appends to one bundle no longer duplicate a position: the second fails with `DbUpdateException` and the upload errors. Decide whether ingestion/demote should retry with a fresh sequence number or lock the root row.
- [ ] **LIC-1** Liberation Sans 1.07.4 (pdf.js `standard_fonts`, shipped with the desktop app) is GPL-2.0 with a font exception: binary distribution needs its source or a written offer (GPL-2.0 §3). The user approved swapping in Liberation Sans 2.x (OFL-1.1), but a later finding changes the recommendation: with our viewer settings (`useSystemFonts` default true, XFA off) pdf.js never requests the Liberation files (`fetchStandardFontData` returns early for everything except Symbol/ZapfDingbats; only `#loadXfaFonts` uses them), and pdf.js's XFA tables (`LiberationSans*Mapping`) are built for 1.07.4, so 2.x could break XFA. New recommendation: delete the four `LiberationSans-*.ttf` and `LICENSE_LIBERATION` (no rendering change, no download). Next: write `docs/tasks/LIC-1.md` and get the user's choice (delete vs swap) and approval for deleting files.
- [ ] **LIC-3** Keep `third-party/` current: versions float (`10.*`), so recheck on every package change and before releases; add an automated license/notice check to CI with OPS-1.
