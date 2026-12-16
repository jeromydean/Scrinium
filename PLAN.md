# Scrinium plan

Read **Current focus** at the start of every task, then only the section your task touches. Finished items move to [docs/HISTORY.md](docs/HISTORY.md); design background is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) and [INGESTION.md](INGESTION.md).

## Current focus

_Overwrite this block at the end of every task (max 15 lines). Don't append._

- **Updated:** 2026-12-16
- **Goal:** Make the system runnable end to end locally.
- **Last done:** Local dev stack (`.\docker\up.ps1`: Postgres, pgAdmin, Solr, SeaweedFS, Keycloak) verified healthy; agent memory moved to this block.
- **Next:** 1) Fix host port forwarding (rootless Podman machine). 2) EF migrations. 3) JWT auth in the API. 4) End-to-end smoke test.
- **Blockers:** Packages need approval: `Microsoft.EntityFrameworkCore.Design` + `dotnet-ef` tool (migrations), `Microsoft.AspNetCore.Authentication.JwtBearer` (auth).
- **Key files:** `docker-compose.yml`, `docker/README.md`, `src/Scrinium.API/Program.cs`, `src/Scrinium.Infrastructure/Persistence/ScriniumDbContext.cs`.
- **Watch out:** Every upload returns 403 until JWT auth is wired (fail closed). `MockDocumentSplitter` fakes two pages per upload.

## Roadmap (open items, highest priority first)

### 1. Runnable locally
- [ ] Host port forwarding: on a rootful Podman WSL machine, published ports refuse connections from Windows (no listener in the VM). Rootless publishing was verified reachable from Windows (2026-12-16 test container). Fix: `podman machine set --rootful=false` + rootless default connection (see docker/README.md troubleshooting), then re-test every service and `.\docker\get-dev-token.ps1` from the host. User-mode networking alone did not help.
- [ ] Database schema creation (EF migrations). No migrations exist yet. Needs `Microsoft.EntityFrameworkCore.Design` and the `dotnet-ef` tool (both need approval).
- [ ] **Wire JWT bearer authentication into the API** (`Microsoft.AspNetCore.Authentication.JwtBearer`, needs approval): Authority `http://localhost:8180/realms/scrinium`, Audience `scrinium-api`, `RequireHttpsMetadata = false` in Development only.
- [ ] End-to-end smoke test: `.\docker\up.ps1`, run API + Worker, upload a file, confirm it is searchable. Blocked by the three items above.

### 2. Security & search
- [ ] Search API endpoint (no endpoint calls `ISearchService.Search*` yet).
- [ ] Map `BundleEndpoints`. Deliberately unmapped: `GetAll`/`Get`/`Delete` do no ACL checks and would leak data.
- [ ] Explicit Solr schema (currently schemaless field guessing; `allowed_access_tokens` must be a multi-valued string field).

### 3. Ingestion & storage
- [ ] **Bundle/Sheet splitting** and hierarchy logic: replace `MockDocumentSplitter` (registered in the API) with a real PDF splitter/normalizer.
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

## Architectural decisions
- **Identity:** a custom `Identity` record wrapping a `Guid` for type safety across the system.
- **Hierarchy:** Bundles contain Sheets; Sheets are ordered by `SequenceNumber`.
- **Persistence:** EF Core with explicit value conversion for `Identity`; ACL tokens load from the `Acls` table, not entity columns.
- **Consistency:** transactional outbox; producers and handlers share `OutboxMessageTypes`.
- **Security:** fail closed: no tokens means no upload and no search results.
- **Containers:** images pinned to specific versions (Postgres 17, pgAdmin 8.14, Solr 9.7, SeaweedFS 3.80, Keycloak 26.0.7). Postgres uses a named volume (NTFS bind mounts break `initdb`).
- **Style:** 2-space indentation, explicit types (no `var`), enforced by `.editorconfig` and the build.
