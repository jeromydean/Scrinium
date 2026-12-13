thought
<|channel>thought
<channel|>```
# Scrinium (Document Manager)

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

## Roadmap

### Phase 1: Foundation
- [ ] Setup Docker Compose (PostgreSQL, SeaweedFS, Solr, Backend).
- [ ] Define Core Domain Models (Bundle, Sheet, Tag, User, ACL).
- [ ] Implement `IStorageService` (SeaweedFS) and `IDatabaseService` (PostgreSQL).
- [ ] Implement **Outbox Pattern** (Outbox table and Background Worker).
- [ ] Implement **`DocumentGenerator.Console`** for automated ingestion and stress testing.
- [ ] Basic Avalonia UI scaffold.

### Phase 2: Ingestion & Storage
- [ ] Implement API-based File Upload workflow.
- [ ] Implement **Bundle/Sheet Splitting** and Hierarchy logic.
- [ ] Implement Metadata management via PostgreSQL.
- [ ] Implement basic file browsing in UI.

### Phase 3: OCR & Search
- [ ] Integrate OCR engine into the ingestion pipeline.
- [ ] Implement Solr synchronization logic (via **Outbox Worker**).
- [ ] Implement **Identity-Aware Search** (Token Injection).
- [ ] Implement Full-text search in UI.

### Phase 4: Advanced Features & Automation
- [ ] Document Tagging & Organization.
- [ ] PDF/Image Viewer integration in Avalonia.
- [ ] **Workflow Automation (Elsa Workflows):** Allow users to define rules triggered by metadata/tag changes.
- [ ] WebAssembly (WASM) deployment support.

## Ingestion Rules
*(See INGESTION.md)*

