# Scrinium plan

Read **Current focus** at the start of every task, then only the section your task touches. Finished items move to [docs/HISTORY.md](docs/HISTORY.md). Terms, request flow and design decisions (with reasons) are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md); ingestion rules are in [INGESTION.md](INGESTION.md).

## Current focus

_Overwrite this block at the end of every task (max 15 lines). Don't append._

- **Updated:** 2026-12-16
- **Goal:** Make the system runnable end to end locally.
- **Last done:** Local dev stack verified healthy; docs aligned (glossary, decisions, non-goals, task template).
- **Next:** 1) Rootless Podman machine (port forwarding). 2) Single document table refactor (before migrations). 3) EF migrations. 4) JWT auth. 5) Smoke test.
- **Blockers:** Packages need approval: `Microsoft.EntityFrameworkCore.Design` + `dotnet-ef` tool (migrations), `Microsoft.AspNetCore.Authentication.JwtBearer` (auth).
- **Key files:** `INGESTION.md` §4, `src/Scrinium.Core/Models/`, `src/Scrinium.Infrastructure/Persistence/ScriniumDbContext.cs`, `docker/README.md`.
- **Watch out:** Code still has separate Bundle/Sheet tables; INGESTION.md's single table is the target. Every upload returns 403 until JWT auth is wired. `MockDocumentSplitter` fakes two pages per upload.

## Non-goals (don't build these)

- Workflow automation (Elsa) until the roadmap's "Later" section.
- Native mobile clients. Clients are Avalonia desktop and WASM only.

## Roadmap (open items, highest priority first)

### 1. Runnable locally
- [ ] Host port forwarding: on a rootful Podman WSL machine, published ports refuse connections from Windows (no listener in the VM). Rootless publishing was verified reachable from Windows (2026-12-16 test container). Fix: `podman machine set --rootful=false` + rootless default connection (see docker/README.md troubleshooting). User-mode networking alone did not help.
  **Done when:** from Windows, `.\docker\get-dev-token.ps1` prints a token, `http://localhost:8983/solr/scrinium/admin/ping` returns OK, and a PUT/GET to `http://localhost:8888/filer/files/<key>` round-trips.
- [ ] **Single document table** (INGESTION.md §4): replace the separate `Bundle`/`Sheet` tables with one document entity where a Bundle has `BundleId = NULL` and a Sheet has a `BundleId`; one level deep; promotion (clear `BundleId`) and demotion (set `BundleId`); keep `OriginalBundleId` provenance; ordering per current bundle. Update repositories, ingestion, Solr indexing (`doc_type` from `BundleId`), endpoints and tests. Do this **before** the first migration.
  **Done when:** one table in the EF model; promote/demote are domain methods that enforce "no deep nesting" and "every document is a bundle or a sheet", each with tests (normal, edge, error); all existing tests pass after updating.
- [ ] Database schema creation (EF migrations). Needs `Microsoft.EntityFrameworkCore.Design` and the `dotnet-ef` tool (both need approval).
  **Done when:** `dotnet ef database update` creates every table on a fresh `.\docker\up.ps1` database, and a test asserts the model has no pending changes.
- [ ] **Wire JWT bearer authentication into the API** (`Microsoft.AspNetCore.Authentication.JwtBearer`, needs approval): Authority `http://localhost:8180/realms/scrinium`, Audience `scrinium-api`, `RequireHttpsMetadata = false` in Development only.
  **Done when:** an upload with a `get-dev-token.ps1` token succeeds and writes ACL rows `user_<sub>`, `role_user`, `dept_engineering`; an upload without a token returns 401; tests cover both.
- [ ] End-to-end smoke test: `.\docker\up.ps1`, run API + Worker, upload a file, confirm it is searchable. Blocked by the items above.
  **Done when:** after an upload as `devuser`, Solr returns its sheets for `devuser`'s tokens and nothing for an unrelated token, and the outbox has no unprocessed messages.

### 2. Security & search
- [ ] Search API endpoint (no endpoint calls `ISearchService.Search*` yet).
- [ ] Map `BundleEndpoints`. Deliberately unmapped: `GetAll`/`Get`/`Delete` do no ACL checks and would leak data.
- [ ] Explicit Solr schema (currently schemaless field guessing; `allowed_access_tokens` must be a multi-valued string field).

### 3. Ingestion & storage
- [ ] **Bundle/Sheet splitting:** replace `MockDocumentSplitter` (registered in the API) with a real PDF splitter/normalizer.
- [ ] Metadata management via PostgreSQL.
- [ ] OCR in the ingestion pipeline.

### 4. Testing & DevOps
- [ ] API endpoint tests (needs `Microsoft.AspNetCore.Mvc.Testing`, needs approval).
- [ ] Container-based integration tests (e.g. Testcontainers) for the repositories, `SolrSearchService` and `SeaweedFSStorageService` against real services (package needs approval).
- [ ] CI/CD pipeline.

### 5. Desktop client
- [ ] Basic file browsing in the UI.
- [ ] Full-text search in the UI.
- [ ] PDF/image viewer integration in Avalonia.
- [ ] Desktop sign-in through the `scrinium-desktop` Keycloak client (Authorization Code + PKCE, loopback redirect).
- [ ] Headless UI integration tests (`Avalonia.Headless.XUnit`; needs approval) once the client has enough UI to test: drive views and view models without a window, inside `dotnet test` and CI.

### 6. Later
- [ ] Document tagging & organization.
- [ ] **Workflow automation (Elsa Workflows):** user-defined rules triggered by metadata/tag changes.
- [ ] WebAssembly (WASM) deployment support.

## Open issues & follow-ups
- [ ] Swagger UI not yet opened in a browser since the Swashbuckle 10.3.1 upgrade.
- [ ] `AddOpenApi()` is registered but `MapOpenApi()` is never called. Map it or remove the registration (Swashbuckle already serves the document).
- [ ] Nothing produces `SheetRemoved` messages yet (no sheet-delete flow); deleting sheets/bundles leaves their blobs and ACL rows behind.
- [ ] Outbox messages that hit `MaxAttempts` are skipped silently (only logged). Add a dead-letter view or alert.
- [ ] Use `TimeProvider` in models (`Bundle`, `OutboxMessage` call `DateTime.UtcNow`) and an `IIdGenerator` instead of `Identity.New()` (AGENTS.md boundary rules).
- [ ] Optional: move `OutboxRepositoryTests` to `Scrinium.Infrastructure.Tests` (would need the SQLite package there too).
