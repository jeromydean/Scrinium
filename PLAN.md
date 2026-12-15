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
**Current Phase:** Transitioning from Infrastructure to API & Ingestion Implementation.  
**Last Milestone:** Infrastructure implementation finished (SeaweedFS, Solr, Outbox Pattern). Note: Search functionality is currently *unsecured*. **Codebase reformatting complete.**

## Feature Checklist & Roadmap

### 1. Core Domain
- [x] Identity Value Object
- [x] Bundle Model
- [x] Sheet Model
- [x] Tag Model
- [x] Repository Interfaces

### 2. Infrastructure (Completed)
- [x] PostgreSQL DbContext (EF Core)
- [x] Bundle Repository
- [x] Sheet Repository
- [x] SeaweedFS Storage Service (Implemented)
- [x] Solr Search Integration (Basic implementation complete, *Requires Security Upgrade*)
- [x] Transactional Outbox Pattern (Outbox table + Background Worker)

### 3. DevOps & Environment
- [x] Docker Compose (Postgres, SeaweedFS (pinned to v3), Solr)
- [ ] CI/CD Pipeline

### 4. API & Ingestion (Done)
- [x] Codebase formatting compliant with `.editorconfig` (No `var` usage).
- [x] API Layer / Controllers implementation.
- [x] File Upload workflow orchestration (API -> SeaweedFS -> DB).
- [x] Security-aware ingestion service signature and consumer alignment.
- [x] DocumentGenerator Console for automated ingestion and stress testing.

### 5. Security & Search (High Priority)
- [ ] **Identity-Aware Search Implementation:** 
    - [ ] Update Solr indexing to include `allowed_access_tokens`.
    - [ ] Implement Token Injection in search queries.

### 6. Phase 2: Ingestion & Storage (Detailed Roadmap)
- [ ] Implement API-based File Upload workflow.
- [ ] Implement **Bundle/Sheet Splitting** and Hierarchy logic.
- [ ] Implement Metadata management via PostgreSQL.
- [ ] Implement basic file browsing in UI.

### 7. Phase 3: OCR & Search (Detailed Roadmap)
- [ ] Integrate OCR engine into the ingestion pipeline.
- [ ] Implement **Identity-Aware Search** (Token Injection).
- [ ] Implement Full-text search in UI.

### 8. Phase 4: Advanced Features & Automation
- [ ] Document Tagging & Organization.
- [ ] PDF/Image Viewer integration in Avalonia.
- [ ] **Workflow Automation (Elsa Workflows):** Allow users to define rules triggered by metadata/tag changes.
- [ ] WebAssembly (WASM) deployment support.

## Architectural Decisions
- **Identity:** Uses a custom Identity record wrapping a Guid for type safety across the system.
- **Hierarchy:** Bundles contain Sheets; Sheets are ordered by SequenceNumber.
- **Persistence:** EF Core with explicit mapping for Identity value object conversion.
- **Indentation:** Strict 2-space indentation as per .editorconfig.
- **Containerization:** Images pinned to stable major versions (Postgres 17, SeaweedFS 3, Solr 9) to ensure environment reproducibility.
- **Coding Style:** Explicit types used throughout (no `var` keyword) per project standards.

## Next Steps
1. Implement the API layer/Controllers.
2. Start work on Identity-Aware Search (indexing ACLs).
3. Implement CI/CD Pipeline.

## ≡ Hand-off Note for Next Session
Infrastructure is fully implemented and adheres to coding standards (no `var`). The Outbox pattern is functional. However, the search functionality lacks security; it does not currently apply ACLs during indexing or querying. **The codebase has been reformatted to remove all `var` usage.** The next priority is either the API layer or bridging the security gap in Solr.

## Ingestion Rules
*(See INGESTION.md)*
