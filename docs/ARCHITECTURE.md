# Scrinium architecture

Reference material: read when a task touches the overall design, a term you don't know, or a decision you want to change. Current work is in [PLAN.md](../PLAN.md); ingestion rules are in [INGESTION.md](../INGESTION.md).

## Overview

Scrinium is a document management system for desktop (Avalonia) and web (WASM) clients. Uploaded files are split into pages (Sheets) grouped in Bundles, stored as blobs in SeaweedFS, described in PostgreSQL, and made searchable in Solr. Search results are filtered by each user's principal tokens, so users only find what they may see.

## Tech stack

- **UI:** C# / Avalonia UI (Desktop & WebAssembly), planned
- **Backend:** .NET 10 Web API + Worker (outbox processor)
- **Database:** PostgreSQL (metadata, hierarchy, ACLs, outbox; the source of truth)
- **Storage:** SeaweedFS (blobs: high-res, preview, thumbnail per page)
- **Search:** Apache Solr (read-only projection of PostgreSQL)
- **Identity:** Keycloak (OIDC; local dev realm in `docker/keycloak/import`)
- **OCR:** Tesseract or similar, planned

## Glossary

| Term | Meaning |
|---|---|
| **Bundle** | A top-level container of pages (one uploaded document, or a re-organized group). **Intended model** (INGESTION.md): a document row whose `BundleId` is `NULL`. **Code today:** a separate `Bundle` class/table (refactor tracked in PLAN.md). |
| **Sheet** | One page that belongs to a Bundle (its `BundleId` is set). Has three blobs: high-res (`BlobKey`), preview, thumbnail. |
| **Promotion / demotion** | Planned: a Sheet becomes a Bundle by clearing its `BundleId`; a Bundle becomes a Sheet by setting one. Hierarchies are one level deep. |
| **OriginalBundleId** | Provenance: the Bundle a page was first ingested into. Set once, never changed by re-organization. |
| **SequenceNumber** | A Sheet's position inside its current Bundle (1-based). INGESTION.md calls this `SheetOrder`; same concept. |
| **Principal token** | A string that grants access: `user_<sub>`, `role_<realm role>`, `dept_<group>`. Built from JWT claims by `AccessTokens.FromClaims`, stored per resource in the `Acls` table (`PrincipalToken`), and indexed in Solr as `allowed_access_tokens`. The code calls these "access tokens" (`AccessTokens`, `allowed_access_tokens`). |
| **JWT access token** | The bearer token Keycloak issues. **Not** the same thing as a principal token: the API turns a JWT's claims into principal tokens. |
| **ACL** | The `Acls` rows (`ResourceId`, `PrincipalToken`) that say which principal tokens may see a Bundle or Sheet. Sheets inherit their Bundle's tokens at ingestion. |
| **Outbox message** | A row in `OutboxMessages` written in the same transaction as the data it describes. `Type` is an `OutboxMessageTypes` constant; `Payload` is `{"id":"..."}` (`OutboxPayload`). The Worker's `OutboxDispatcher` processes it. |
| **doc_type** | Solr field separating document kinds: `bundle` or `sheet`. |
| **Blob key** | The SeaweedFS filer key (a GUID) of a stored asset, under `/filer/files/<key>`. |
| **Virtual splitting / assembly** | Splitting a normalized PDF into per-page Sheets at ingestion; later, stitching Sheets' high-res blobs back into a PDF on demand. |
| **Fail closed** | When identity or tokens are missing, deny (403 on upload, empty search results) rather than allow. |

## Request flow

```mermaid
sequenceDiagram
  participant C as Client
  participant A as API
  participant S as SeaweedFS
  participant P as PostgreSQL
  participant W as Worker
  participant R as Solr
  C->>A: POST /api/documents/upload (JWT)
  A->>A: AccessTokens.FromClaims + UploadValidator
  A->>S: PUT high-res, preview, thumbnail per page
  A->>P: Bundle + Sheets + ACLs + outbox messages (one transaction)
  W->>P: poll unprocessed outbox messages
  W->>P: load entity + ACL tokens
  W->>R: index document with doc_type + allowed_access_tokens
  C->>A: search (planned endpoint)
  A->>R: q=... fq=doc_type fq=allowed_access_tokens:(caller's tokens)
```

## Components

1. **Client (Avalonia):** user interaction, document viewing and management (planned).
2. **API:** validates uploads, coordinates SeaweedFS writes, and writes metadata, ACLs and outbox messages in one PostgreSQL transaction. Never writes to Solr.
3. **Worker:** polls the outbox and updates Solr (`OutboxDispatcher` + one handler per message type). Failed messages are retried up to `OutboxDispatcher.MaxAttempts`.
4. **PostgreSQL:** the single source of truth for metadata, hierarchy, ACLs and the outbox.
5. **SeaweedFS:** blob storage, accessed through the filer's plain HTTP API.
6. **Solr:** a read-only projection; can always be rebuilt from PostgreSQL.

## Decisions (and why)

Change one of these only with the user's agreement; record the new decision here.

| Decision | Why |
|---|---|
| **SeaweedFS for blobs** (not MinIO) | Built for very many small files (pages, previews, thumbnails) with O(1) disk seeks; scales out by adding volume servers; plain HTTP PUT/GET/DELETE through the filer, so no S3 SDK; Apache 2.0 (MinIO moved to AGPL). |
| **Solr for search** (not Elasticsearch/OpenSearch or PostgreSQL full-text) | Team familiarity; Apache 2.0; cached filter queries (`fq`) make token-based ACL filtering fast at index level; keeps full-text/OCR search load off the transactional database. |
| **PostgreSQL is the source of truth; Solr is a projection** | One place decides what exists and who may see it; the index can be rebuilt at any time. |
| **Transactional outbox** | The database and the index can't share a transaction. Writing the outbox message in the same transaction as the data guarantees the index catches up, without fragile dual writes. |
| **Principal tokens in the index** | Filtering inside the search (not after it) prevents leaking results and keeps paging and counts correct. |
| **Single document table with promotion/demotion** (INGESTION.md) | Lets users re-organize freely: any page can become its own bundle and back, while `OriginalBundleId` keeps provenance. |
| **Keycloak (OIDC)** | Standard tokens; realm roles and groups map directly onto `role_` and `dept_` principal tokens. |
| **Fail closed** | A missing identity must never widen access. |
| **`Identity` record wrapping `Guid`** | Type safety for ids across layers; EF value conversion keeps the schema plain `uuid`. |
| **Pinned container versions** | Reproducible dev environments (versions in `docker-compose.yml`). Postgres uses a named volume because NTFS bind mounts break `initdb`. |

An earlier prototype used MinIO, Apache Tika, Gotenberg and Redis. Don't reintroduce them without a new decision above.
