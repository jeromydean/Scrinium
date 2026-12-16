# Scrinium plan

Read **Current focus** at the start of every task, then only the item your task touches. Finished items move to [docs/HISTORY.md](docs/HISTORY.md). Terms, request flow and design decisions (with reasons) are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md); ingestion rules are in [INGESTION.md](INGESTION.md).

**"Implement <ID>"** (e.g. `implement DOC-1`) means: find the item below. If it links a spec in `docs/tasks/`, that spec is your task (goal, done when, files, out of scope). If it has no spec, write `docs/tasks/<ID>.md` from [docs/TASK_TEMPLATE.md](docs/TASK_TEMPLATE.md), then **stop and ask the user to review it** before writing code. Items marked *(user)* are done by the user, not an agent.

## Current focus

_Overwrite this block at the end of every task (max 15 lines). Don't append._

- **Updated:** 2026-12-16
- **Goal:** Make the system runnable end to end locally.
- **Last done:** DEV-1: Podman machine is rootless; every dev service is reachable from Windows (`.\docker\get-dev-token.ps1` works).
- **Next:** DOC-1 (spec ready) -> DOC-2 ... DOC-5 -> DB-1 -> AUTH-1 -> E2E-1.
- **Blockers:** Packages need approval: `Microsoft.EntityFrameworkCore.Design` + `dotnet-ef` tool (DB-1), `Microsoft.AspNetCore.Authentication.JwtBearer` (AUTH-1).
- **Key files:** `docs/tasks/DOC-1.md`, `INGESTION.md` §4, `src/Scrinium.Core/Models/`.
- **Watch out:** Code still has separate Bundle/Sheet tables; INGESTION.md's single table is the target. Every upload returns 403 until AUTH-1. `MockDocumentSplitter` fakes two pages per upload.

## Non-goals (don't build these)

- Workflow automation (Elsa) until the roadmap's "Later" section.
- Native mobile clients. Clients are Avalonia desktop and WASM only.

## Roadmap (open items, highest priority first)

### 1. Runnable locally
**Single document table** (INGESTION.md §4), in five slices. Finish all five **before DB-1**, so the first migration has the right schema.
- [ ] **DOC-1** `Document` domain entity with promote/demote rules (Core only). Spec: [docs/tasks/DOC-1.md](docs/tasks/DOC-1.md)
- [ ] **DOC-2** EF mapping + `IDocumentRepository`: one `Documents` table, self-referencing `BundleId -> Id`, index on (`BundleId`, `SequenceNumber`); repository add/get/update, `GetChildrenAsync` (ordered), `HasChildrenAsync`, loads ACL tokens. Old tables stay until DOC-5.
  **Done when:** SQLite tests cover add/get, children ordering, and that promote/demote persist.
- [ ] **DOC-3** Ingestion and hierarchy on `Document`: `DocumentIngestionService` creates bundle/sheet Documents; a hierarchy service promotes/demotes through the repository and rejects demoting a bundle that has children.
  **Done when:** ingestion integration tests pass against the `Documents` table; tests cover promote, demote, and demote-with-children (error).
- [ ] **DOC-4** Worker + Solr on `Document`: one index method and handler; `doc_type` is `bundle` or `sheet` from `IsBundle`; promote/demote re-index the document.
  **Done when:** handler and `SolrSearchService` tests updated and passing; a promote produces an outbox message that re-indexes with `doc_type=bundle`.
- [ ] **DOC-5** Remove `Bundle`, `Sheet`, their repositories and DbSets; update endpoints, DocumentGenerator and tests.
  **Done when:** no references to the old types remain and the Definition of done passes.

- [ ] **DB-1** EF migrations. Needs `Microsoft.EntityFrameworkCore.Design` and the `dotnet-ef` tool (both need approval).
  **Done when:** `dotnet ef database update` creates every table on a fresh `.\docker\up.ps1` database, and a test asserts the model has no pending changes.
- [ ] **AUTH-1** JWT bearer authentication in the API (`Microsoft.AspNetCore.Authentication.JwtBearer`, needs approval): Authority `http://localhost:8180/realms/scrinium`, Audience `scrinium-api`, `RequireHttpsMetadata = false` in Development only.
  **Done when:** an upload with a `get-dev-token.ps1` token succeeds and writes ACL rows `user_<sub>`, `role_user`, `dept_engineering`; an upload without a token returns 401; tests cover both.
- [ ] **E2E-1** End-to-end smoke test: `.\docker\up.ps1`, run API + Worker, upload a file, confirm it is searchable. Needs everything above.
  **Done when:** after an upload as `devuser`, Solr returns its sheets for `devuser`'s tokens and nothing for an unrelated token, and the outbox has no unprocessed messages.

### 2. Security & search
- [ ] **SEARCH-1** Search API endpoint (nothing calls `ISearchService.Search*` yet).
- [ ] **API-1** Document browsing endpoints with ACL checks (replaces the unmapped `BundleEndpoints`, which do no ACL checks and would leak data).
- [ ] **SOLR-1** Explicit Solr schema (currently schemaless guessing; `allowed_access_tokens` must be a multi-valued string field).

### 3. Ingestion & storage
- [ ] **ING-1** Real PDF splitter/normalizer to replace `MockDocumentSplitter` (registered in the API).
- [ ] **ING-2** Metadata management via PostgreSQL (date, correspondent, document type; INGESTION.md §5).
- [ ] **ING-3** OCR in the ingestion pipeline.

### 4. Testing & DevOps
- [ ] **TEST-1** API endpoint tests (needs `Microsoft.AspNetCore.Mvc.Testing`, needs approval).
- [ ] **TEST-2** Container-based integration tests (e.g. Testcontainers) for repositories, `SolrSearchService` and `SeaweedFSStorageService` against real services (package needs approval).
- [ ] **OPS-1** CI/CD pipeline.

### 5. Desktop client
- [ ] **UI-1** Basic file browsing.
- [ ] **UI-2** Full-text search.
- [ ] **UI-3** PDF/image viewer.
- [ ] **UI-4** Sign-in through the `scrinium-desktop` Keycloak client (Authorization Code + PKCE, loopback redirect).
- [ ] **UI-5** Headless UI integration tests (`Avalonia.Headless.XUnit`; needs approval) once the client has enough UI to test: drive views and view models without a window, inside `dotnet test` and CI.

### 6. Later
- [ ] **LATER-1** Document tagging & organization.
- [ ] **LATER-2** Workflow automation (Elsa Workflows): user-defined rules triggered by metadata/tag changes.
- [ ] **LATER-3** WebAssembly (WASM) deployment.

## Open issues & follow-ups
- [ ] **ISSUE-1** Swagger UI not yet opened in a browser since the Swashbuckle 10.3.1 upgrade.
- [ ] **ISSUE-2** `AddOpenApi()` is registered but `MapOpenApi()` is never called. Map it or remove the registration (Swashbuckle already serves the document).
- [ ] **ISSUE-3** Nothing produces `SheetRemoved` messages yet (no delete flow); deleting documents leaves their blobs and ACL rows behind.
- [ ] **ISSUE-4** Outbox messages that hit `MaxAttempts` are skipped silently (only logged). Add a dead-letter view or alert.
- [ ] **ISSUE-5** Use `TimeProvider` in models (`DateTime.UtcNow` today) and an `IIdGenerator` instead of `Identity.New()` (AGENTS.md boundary rules).
- [ ] **ISSUE-6** Optional: move `OutboxRepositoryTests` to `Scrinium.Infrastructure.Tests` (would need the SQLite package there too).
