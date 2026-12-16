# Scrinium (Document Manager) - Project Roadmap & Progress

## Overview
A high-performance, scalable document management system named **Scrinium**, designed for desktop (Avalonia) and web (WASM) clients, utilizing distributed storage, relational metadata, and enterprise search.

## Tech Stack
- **UI:** C# / Avalonia UI (Desktop & WebAssembly)
- **Backend:** .NET 10+ Web API
- **Database:** PostgreSQL (Relational Metadata & ACID compliance)
- **Storage:** SeaweedFS (Object Storage)
- **Search:** Apache Solr (Full-text search projection)
- **OCR/Processing:** Tesseract or similar OCR engine

## Architecture
1. **Client (Avalonia):** Handles user interaction, document viewing, and management.
2. **API Service (.NET):** The orchestrator. Manages transactions in PostgreSQL, coordinates file storage in SeaweedFS, and synchronizes search projections in Solr using a **Transactional Outbox pattern** to ensure consistency.
3. **Database (PostgreSQL):** The single source of truth for all document metadata, hierarchy, and user data. Includes an `Outbox` table to track required synchronization tasks and an **ACL (Access Control List)** for security.
4. **Storage (SeaweedFS):** Stores the raw binary data (blobs) of documents and individual pages.
5. **Search (Solr):** A read-optimized index of the PostgreSQL metadata and OCR text. Implements **Security Token Injection** to ensure users only see authorized results.

## Security & Identity Strategy
To ensure high-performance, secure searching, the system uses a **Polymorphic Security Token** approach:
- **Principal-based Filtering:** Every document in Solr contains an `allowed_access_tokens` field (e.g., `user_123`, `role_admin`, `dept_finance`).
- **Identity Expansion:** The API layer expands the user's identity (from Keycloak/Internal) into a set of tokens *before* querying Solr.
- **Search-Level Security:** Solr filters results at the index level using the expanded tokens, preventing "Leaky Search" and ensuring sub-millisecond authorization.

## Project Status
**Current Phase:** API & Ingestion hardening. Code builds, tests and formatting pass, but the stack has **not yet been run end-to-end** against Docker.  
**Last Milestone (2026-12-16):** Review-and-fix pass. Fixed the outbox type mismatch (nothing was ever indexed), invalid Solr requests and URLs, Solr query injection, missing ACL writes, an upload crash (invalid blob content type), the Worker's scoped-in-singleton DI bug, the truncated `docker-compose.yml`, and the uncompilable DocumentGenerator. See **Open Issues & Follow-ups** for what is still missing.

## Feature Checklist & Roadmap

### 1. Core Domain
- [x] Identity Value Object
- [x] Bundle Model
- [x] Sheet Model
- [x] Tag Model
- [x] Repository Interfaces

### 2. Infrastructure
- [x] PostgreSQL DbContext (EF Core)
- [ ] Database schema creation (EF migrations). No migrations exist yet. Needs the `Microsoft.EntityFrameworkCore.Design` package and the `dotnet-ef` tool (both need approval).
- [x] Bundle Repository
- [x] Sheet Repository
- [x] ACL Repository (read and write)
- [x] SeaweedFS Storage Service
- [x] Solr Search Integration: base URL must point at a core (`.../solr/scrinium/`); escaped queries, `doc_type` + `allowed_access_tokens` filters, valid JSON update/delete bodies.
- [ ] Explicit Solr schema (currently relies on schemaless field guessing; `allowed_access_tokens` must be a multi-valued string field).
- [x] Transactional Outbox Pattern: shared `OutboxMessageTypes`, serializer-built payloads (`OutboxPayload`), `OutboxDispatcher` with per-message retry count (`MaxAttempts` = 5), and unknown types no longer block the queue.

### 3. DevOps & Environment
- [x] Docker Compose (Postgres 17, SeaweedFS 3.80, Solr 9 with `scrinium` core). Rewritten 2026-12-16 (previous file was truncated). Requires `POSTGRES_PASSWORD` env var. Not yet started/verified.
- [ ] End-to-end smoke test: `docker compose up`, run API + Worker, upload a file, confirm it is searchable.
- [ ] CI/CD Pipeline

### 4. API & Ingestion
- [x] Codebase formatting compliant with `.editorconfig` (No `var` usage).
- [x] Upload endpoint (`POST /api/documents/upload`): size, MIME type and file-signature validation (`UploadValidator`), 51 MB request size limit, `bundleId` optional (omitted = new bundle; unknown = 404; no access = 403).
- [x] File Upload workflow orchestration (API -> SeaweedFS -> DB), with orphaned-blob cleanup on failure.
- [x] Security-aware ingestion: caller tokens become ACL rows for the bundle and its sheets; empty tokens rejected; appending requires access to the bundle; sequence numbers continue within a bundle.
- [x] DocumentGenerator console: compiles, is in the solution, reads `ConnectionStrings__DefaultConnection` from the environment.
- [x] Integration tests for the document ingestion workflow (SQLite in-memory).
- [ ] Map `BundleEndpoints`. Deliberately unmapped: `GetAll`/`Get`/`Delete` do no ACL checks and would leak data.
- [ ] API endpoint tests (needs `Microsoft.AspNetCore.Mvc.Testing`, which needs approval).

### 5. Security & Search (High Priority)
- [x] **Identity-Aware Search Implementation:**
    - [x] Update Solr indexing to include `allowed_access_tokens` (from ACL rows).
    - [x] Implement Token Injection in search queries (escaped, fail-closed when no tokens).
    - [x] Claims -> token expansion (`AccessTokens`: `user_`, `role_`, `dept_`).
- [ ] **Configure authentication (Keycloak/JWT).** None is configured, so every upload currently gets 403 (no tokens). Uploads fail closed until this is done.
- [ ] Search API endpoint (no endpoint calls `ISearchService.Search*` yet).

### 6. Phase 2: Ingestion & Storage (Detailed Roadmap)
- [x] Implement API-based File Upload workflow.
- [ ] Implement **Bundle/Sheet Splitting** and Hierarchy logic. `MockDocumentSplitter` is still registered in the API and fakes two text pages per upload; it needs a real PDF splitter/normalizer.
- [ ] Implement Metadata management via PostgreSQL.
- [ ] Implement basic file browsing in UI.

### 7. Phase 3: OCR & Search (Detailed Roadmap)
- [ ] Integrate OCR engine into the ingestion pipeline.
- [x] Implement **Identity-Aware Search** (Token Injection). Duplicate of section 5.
- [ ] Implement Full-text search in UI.

### 8. Phase 4: Advanced Features & Automation
- [ ] Document Tagging & Organization.
- [ ] PDF/Image Viewer integration in Avalonia.
- [ ] **Workflow Automation (Elsa Workflows):** Allow users to define rules triggered by metadata/tag changes.
- [ ] WebAssembly (WASM) deployment support.

## Open Issues & Follow-ups
- [x] Swagger/OpenApi version conflict: Swashbuckle upgraded 7.2.0 -> 10.3.1 (Microsoft.OpenApi 2.x, matches `Microsoft.AspNetCore.OpenApi` 10). Swagger UI not yet opened in a browser to confirm.
- [ ] `AddOpenApi()` is registered but `MapOpenApi()` is never called. Either map it or remove the registration (Swashbuckle already serves the document).
- [ ] Nothing produces `SheetRemoved` messages yet (no sheet-delete flow), and deleting sheets/bundles leaves their blobs and ACL rows behind.
- [ ] Outbox messages that hit `MaxAttempts` are skipped silently (only logged). Add a dead-letter view or alert.
- [ ] Use `TimeProvider` in models (`Bundle`, `OutboxMessage` call `DateTime.UtcNow`) and an `IIdGenerator` instead of `Identity.New()` (AGENTS.md boundary rules).
- [x] `Microsoft.EntityFrameworkCore.Sqlite` in `Scrinium.Ingestion.Tests` approved (2026-12-16). Optional: move `OutboxRepositoryTests` to `Scrinium.Infrastructure.Tests` (would need the package there too).
- [x] Cleanup (approved 2026-12-16): removed `Class1.cs` leftovers, placeholder `UnitTest1.cs` files and the empty `GlobalSuppressions.cs`; renamed `agents.md` -> `AGENTS.md` in git.
- [x] Untracked search-result PDF removed from the repo root.

## Architectural Decisions
- **Identity:** Uses a custom Identity record wrapping a Guid for type safety across the system.
- **Hierarchy:** Bundles contain Sheets; Sheets are ordered by SequenceNumber.
- **Persistence:** EF Core with explicit mapping for Identity value object conversion.
- **Indentation:** Strict 2-space indentation as per .editorconfig.
- **Containerization:** Images pinned to stable major versions (Postgres 17, SeaweedFS 3, Solr 9) to ensure environment reproducibility.
- **Coding Style:** Explicit types used throughout (no `var` keyword) per project standards.

## Next Steps
1. Add EF migrations and configure authentication (both block any real use).
2. Run the end-to-end smoke test against `docker compose`.
3. Replace `MockDocumentSplitter` with a real PDF splitter.
4. Implement CI/CD Pipeline.

## ≡ Hand-off Note for Next Session
2026-12-16: A review found that the earlier "done" items for search security, Docker Compose and DocumentGenerator were not actually working. Those were fixed and covered by 112 unit/integration tests (build 0 warnings, tests pass, `dotnet format` clean). Configuration: non-secret URLs live in `appsettings.json` (`Storage:SeaweedFS:BaseUrl`, `Search:Solr:BaseUrl`); the connection string must come from user-secrets or the `ConnectionStrings__DefaultConnection` env var. The system still cannot run for real until migrations and authentication exist (see Next Steps).

## Ingestion Rules
*(See INGESTION.md)*
