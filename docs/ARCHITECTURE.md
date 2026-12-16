# Scrinium architecture

Reference material: read when a task touches the overall design. Current work is tracked in [PLAN.md](../PLAN.md); ingestion rules are in [INGESTION.md](../INGESTION.md).

## Overview

A high-performance, scalable document management system named **Scrinium**, designed for desktop (Avalonia) and web (WASM) clients, utilizing distributed storage, relational metadata, and enterprise search.

## Tech stack

- **UI:** C# / Avalonia UI (Desktop & WebAssembly)
- **Backend:** .NET 10 Web API + Worker (outbox processor)
- **Database:** PostgreSQL (relational metadata, ACLs, outbox; ACID)
- **Storage:** SeaweedFS (object storage for blobs)
- **Search:** Apache Solr (full-text search projection)
- **Identity:** Keycloak (OIDC; local dev realm in `docker/keycloak/import`)
- **OCR/Processing:** Tesseract or similar OCR engine (planned)

## Components

1. **Client (Avalonia):** Handles user interaction, document viewing, and management.
2. **API Service (.NET):** The orchestrator. Manages transactions in PostgreSQL, coordinates file storage in SeaweedFS, and writes outbox messages in the same transaction as the data.
3. **Worker (.NET):** Polls the outbox and synchronizes the Solr projection (`OutboxDispatcher` + one handler per message type).
4. **Database (PostgreSQL):** The single source of truth for all document metadata, hierarchy, and user data. Includes an `OutboxMessages` table and an `Acls` table (resource -> principal token).
5. **Storage (SeaweedFS):** Stores the raw binary data (blobs) of documents and individual pages (high-res, preview, thumbnail).
6. **Search (Solr):** A read-optimized index of the PostgreSQL metadata and OCR text. Every document carries `doc_type` and `allowed_access_tokens`.

## Security and identity strategy

Search uses **polymorphic security tokens**:

- **Principal-based filtering:** Every document in Solr has an `allowed_access_tokens` field (e.g. `user_123`, `role_admin`, `dept_finance`), copied from the ACL rows in PostgreSQL.
- **Identity expansion:** The API expands the caller's identity (JWT claims from Keycloak: `sub`, `role`, `department`) into tokens with `AccessTokens.FromClaims` *before* querying Solr.
- **Search-level security:** Solr filters results at the index level with an escaped filter query on those tokens. A caller with no tokens gets no results (fail closed).
