# Scrinium architecture review (2026-12-20)

Reference material: a review of the architecture against the goal of an enterprise document management system that grows with companies and can scale out any layer. Findings are numbered F1–F8; the decisions they raise are numbered D1–D20 and tracked in [Decision log](#decision-log). When a decision is made, record it as a row in [ARCHITECTURE.md](ARCHITECTURE.md) "Decisions (and why)", add the work to [PLAN.md](../PLAN.md), and set its status here.

> **Since SEARCH-14 (2026-12-21) Scrinium searches with OpenSearch, not Solr.** This review describes the Solr design of 2026-12-20; its Solr findings (join, compositeId routing, commits) are history. The current design is in `docs/ARCHITECTURE.md`.

## Summary

The backbone is right, but five structural choices will block horizontal scaling and enterprise features if they are not changed during alpha. The backbone: PostgreSQL as the source of truth, Solr as a rebuildable copy, and a transactional outbox between them. The five choices:

1. Ingestion runs inside the upload request (F1).
2. The outbox Worker can't run as several instances (F2).
3. A bundle is identified by its root sheet, which is page 1 (F3).
4. ACLs have no permission levels and no inheritance (F4).
5. Storage is tied to the SeaweedFS filer API (F6).

**Scope:** `docs/ARCHITECTURE.md`, `INGESTION.md`, `PLAN.md`, and the code for upload, ingestion, outbox, Worker, Solr query and indexing, storage, promote/demote and bundle reading, plus every open roadmap item. No code was changed.

## Decisions to keep

These hold up at enterprise scale and should not be reopened.

- **PostgreSQL as the source of truth, Solr as a rebuildable copy, kept in step by a transactional outbox.** `SheetIndexingHandler` reads the current state from the database instead of applying deltas, so a message can be repeated or arrive out of order without harm. That is what makes the Worker safe to scale out.
- **Principal tokens filtered inside Solr**, not after the query, so paging and counts stay correct.
- **Fail closed, and 404 instead of 403**, so missing identity never widens access and ids can't be probed.
- **Renditions and page text keyed by page** (source file + index), so reorganizing never touches them and identical uploads share them.
- **Tika and Gotenberg as separate services**, so parsing of untrusted files stays out of the API process and scales on its own.
- **Explicit Solr schema** added by the Worker, with a rebuild command.

## F1: Ingestion runs inside the upload request

The whole ingestion runs in the HTTP upload call, inside one open database transaction, and every planned pipeline step makes this worse. `DocumentIngestionService.IngestSeekableAsync` opens the transaction and only then, before committing:

- uploads the original
- splits it and extracts metadata
- PUTs 3 renditions per page, one after another
- saves every sheet and every outbox row separately (`SaveChangesAsync` per repository `AddAsync`)

A 300-page PDF means about 900 blob PUTs and about 600 database round trips, all holding a pooled connection and an open transaction. ING-1 (real rendering), CONV-1 (Gotenberg, seconds to minutes per file), ING-5 (Tika) and ING-3 (OCR) all plug into this same call. The result: request timeouts, a drained connection pool, and an API that can't be scaled separately from CPU-heavy work.

**Recommendation (D4):** split ingestion into stages before ING-1, CONV-1 and ING-5 start.

1. **Upload:** store the original blob, write `SourceFile(status=Pending)` plus a job row, and return `202` with the document id. The bundle and document number can be created here, so the user gets a number at once.
2. **Processing workers** (their own deployable, scaled on queue depth): convert, then split and render, then extract, then OCR. Each step is retryable and writes its results (sheets, page text, metadata) in a short transaction, followed by index events.
3. **Client:** shows a "processing" state until the document is ready.

Run PDF rendering (ING-1) out of process too. The reason for isolating Tika and Gotenberg applies equally to PDFium or image libraries parsing hostile PDFs.

## F2: The outbox Worker can't scale out and tops out at about 2 messages per second

One Worker processes at most about 2 messages per second, and two Workers would process the same messages twice.

| Problem | Where | Effect | Fix |
|---|---|---|---|
| Messages are read without being claimed | `OutboxRepository.GetUnprocessedAsync` | Two Workers process the same rows | `SELECT … FOR UPDATE SKIP LOCKED` with a lease (`LockedUntil`) |
| Takes 10 messages, then sleeps 5 s even when the batch was full | `Worker.cs` (`BatchSize`, `PollInterval`) | About 2 messages/s: a 300-page upload takes about 2.5 min to become searchable; a 1M-sheet rebuild (SEARCH-3) about 6 days | Loop again at once when the batch was full; `LISTEN/NOTIFY` for low latency |
| Hard commit on every document (`update?commit=true`) | `SolrSearchService.UpdateUrl` | A new searcher per sheet; under load Solr fails with "too many warming searchers" | `commitWithin` or `autoSoftCommit`; index a whole batch in one update request |
| About 5–7 queries per message | `SheetIndexingHandler`, `SheetRepository.GetByIdAsync` | Database load grows with every page | Load sheets, roots, files and metadata per batch |
| Processed rows are never deleted | `OutboxMessages` | Table grows without limit | Retention job, or partition by month |

**Structural problem for LATER-2.** A message has a single `ProcessedAt`, and messages are filtered by handler type, so the outbox is a work queue with one consumer per message type. Once Elsa workflows also need to react to `BundleTagged`, the indexer and the workflow engine can't both consume it.

**Recommendation (D5):** model the outbox as an event log with per-consumer progress (a subscription table or a checkpoint per consumer), claimed with `SKIP LOCKED`. A message broker (Kafka, RabbitMQ) is still premature: PostgreSQL with `SKIP LOCKED` handles thousands of messages per second.

## F3: A bundle is identified by its first page

Replace "bundle = root sheet" with a `Bundles` table; this is the modeling decision most worth reversing. Without a bundle row, everything that belongs to a document lands on the root sheet: identity, document number and ACL today; tags (LATER-1), metadata (ING-2), workflow state (LATER-2), retention and audit later. But the root sheet is also page 1:

- **The bundle id is page 1's id.** Promoting or deleting page 1 changes or destroys the bundle's identity, breaking links, workflow instances and audit references. ISSUE-3 ("deleting a root needs a rule for its children") is this problem showing.
- **Page 3 can't be made the first page** without changing which bundle it is.
- **Moves rewrite every later page.** `SheetHierarchyService.PromoteAsync` shifts each later sibling one row at a time, each with its own save and index message. Moving page 2 out of a 1,000-page bundle means 998 updates and 998 index messages.

**Recommendation (D3):** add a `Bundles` (or `Documents`) table holding a stable id, document number, ACL, tags, metadata, status and timestamps.

- Sheets get `BundleId` and a sparse or fractional `Position`, so a move or reorder touches one row.
- Promote becomes "create a bundle and move the sheet"; demote becomes "move the sheet".
- In Solr, index the bundle as its own document (`doc_type=bundle`, holding ACL tokens and tags) and join sheets on `bundle_id`. The query pattern stays the same, with a stable key.

This reshapes API-1, ING-2, LATER-1, ISSUE-3 and ISSUE-9, so it must be decided before any of them.

## F4: The ACL model is too thin for an enterprise system

- **No permission levels (D6).** Anyone who can see a bundle can append to it and promote or demote it: `EnsureAccess` and `GetAccessibleRootAsync` only check the same tokens used for reading. Needed: at least read / write / delete / manage ACL. Only read tokens go into Solr.
- **No inheritance or containers (D7).** Setting ACLs per bundle across millions of bundles can't be managed: "Finance can now see invoices" becomes millions of row edits and a re-index of all of them. Most document management systems have a container (cabinet, library or workspace) whose ACL bundles inherit by default. It also shrinks the Solr filter to a small, cacheable set of container ids.
- **Tokens built from mutable names (D20).** `dept_<group name>` and `role_<name>` break when a group is renamed; use stable group ids. Large Active Directory tenants with hundreds of nested groups also bloat JWTs: plan to resolve group membership on the server, cached, instead of only from claims. Group changes only take effect at the next token refresh (up to 1 h).
- **The Solr join cost at scale is unmeasured (D8).** The filter text contains `user_<sub>`, so each user's filter is unique and the filter cache helps little. For a user with broad access, each query joins across a huge set of roots. Containers (D7), or copying the tokens onto every sheet (bundles are small and ACL changes rare), are the two fixes. Benchmark with about 10M sheets before committing.
- The `Acls` table has no unique index on (`ResourceId`, `PrincipalToken`).

## F5: Solr sharding is noted but not designed

The join, the collapse and `unique(root_id)` facet counts all need a bundle's documents on one shard. Routing by bundle with SolrCloud's compositeId router means the Solr document id must carry the route (`bundleId!sheetId`). Today that route changes when a sheet moves to another bundle, so the document must be deleted in one place and added in another. With a stable bundle id (D3) and the routed id scheme (D9) decided now, this is easy; after go-live it means re-indexing everything. Also, `SolrSearchService` points at a single core URL; SolrCloud needs a collection behind a load balancer or a ZooKeeper-aware client.

## F6: Blob storage should speak S3, and renditions shouldn't all pass through the API

- **S3 API instead of the filer API (D10).** Enterprises often require their own object store (Azure Blob, AWS S3, NetApp, Ceph). SeaweedFS has an S3 gateway, so keep SeaweedFS but give `IStorageService` S3 semantics. That brings presigned URLs (direct uploads, direct rendition reads) and removes the single flat filer directory (`/filer/files/<key>`) with tens of millions of entries. If the filer stays, its metadata store must be shared (PostgreSQL, Redis or Cassandra) to run more than one filer; the default embedded store means one filer.
- **Every thumbnail streams through the API (D11)** with about 4–5 database queries per request (`BundleReader.OpenRenditionAsync` → `SheetRepository.GetByIdAsync` also loads ACLs and page text). A result page of 50 rows means about 250 queries and all bytes through the API. Either issue short-lived signed rendition URLs with the search response, or add a lean "authorize sheet" query.
- **50 MB cap and in-memory buffering (D12).** Scanned enterprise documents exceed 50 MB. Plan resumable uploads (tus, or S3 multipart via presigned URLs).
- **Orphan blobs:** a crash between the blob PUT and the commit leaves blobs nothing refers to. Cleanup is best effort only; a periodic reconciliation job is needed.

## F7: Enterprise must-haves missing from the roadmap

AGENTS.md mentions PHI, which suggests healthcare and HIPAA (D2). If so, these are not "later":

- **Audit trail (D14):** who viewed, downloaded, changed or shared what. Append-only, fed by the same events as the outbox.
- **Versioning (D13):** replacing or adding a version of a document. The model has no place for it today.
- **Deletion, retention and legal hold (D15):** ISSUE-3 is only the start. Soft delete and purge across PostgreSQL, Solr and blobs, with source-file reference counting.
- **Encryption at rest** for blobs (SeaweedFS `-encryptVolumeData`, or S3 server-side encryption), and TLS between services.
- **Operations:** OpenTelemetry tracing and metrics, health and readiness endpoints, rate limiting, `ForwardedHeaders` behind a load balancer, CORS (needed for LATER-3).
- **Multi-tenancy (D1):** there is no tenant id anywhere and the `DocumentNumbers` sequence is global. The most expensive thing to add later.

## F8: Smaller items worth doing early

- **UUIDv4 primary keys (D17).** `Identity.New()` uses `Guid.NewGuid()`; random keys fragment PostgreSQL B-tree indexes at scale. `Guid.CreateVersion7()` is a one-line change now. Fold it into ISSUE-5 (`IIdGenerator`).
- **One unit of work per operation** instead of `SaveChangesAsync` in every repository method.
- **Pull TEST-2 (Testcontainers) forward.** `SKIP LOCKED`, sequences and locking can't be tested on SQLite.
- **Pull OPS-1 (CI) forward.**
- **Deep paging:** `offset` up to 10,000 with collapse is expensive in Solr; fine for now, revisit with cursor-based paging if needed.

## Planned roadmap items

| Item | Challenge |
|---|---|
| **ING-1** | Measure storage before committing to "cut each PDF page out" (D19): fonts and images shared across pages can be copied into every page PDF, sometimes 10× the original or more. The desktop uses thumbnails and page PDFs, not the **preview** rendition: drop it or render it lazily through RENDER-1 (D18). Run rendering out of process (F1). |
| **CONV-1, ING-5, ING-3** | All are pipeline stages: do the staged pipeline (D4) first. Tika reports each document's language: use it for SEARCH-5 (per-language `text_xx` fields) instead of one global setting. |
| **ING-2, LATER-1, LATER-4** | Their open "bundle level vs root document" questions mostly disappear with a `Bundles` table (D3). |
| **API-1** | Wait for D3, or it will be rewritten. Add permission levels (D6) at the same time. |
| **SEARCH-4** | `unique(root_id)` is exact only on one shard. Accept approximate counts (`hll`) once sharded, or count bundle documents. |
| **SEARCH-5** | Per-document language from Tika (see above). |
| **LATER-2 (Elsa)** | Needs the event log with per-consumer progress (D5) and permission levels (D6, "who may set which tag"). |
| **LATER-3 (WASM)** | Avalonia in the browser draws to a canvas: screen-reader support, browser find, text selection and WCAG / Section 508 compliance are weaker than in a normal web UI, and enterprise buyers check these (D16). Consider a native web front end (e.g. Blazor) reusing `Scrinium.Client`'s API client, with Avalonia for desktop. |
| **ASM-2** | Whole-bundle PDFs of 1,000+ pages should be built asynchronously or streamed, not assembled in one request. |
| **RENDER-1** | Good; make it the normal path for previews (D18). |
| **UI-8** | Fine as planned. Embedded-webview sign-in can run into enterprise Conditional Access or device-bound MFA; the system-browser fallback already recorded covers it. |
| **TEST-2, OPS-1** | Move up (F8). |

## Suggested order

1. Decide D1 (tenancy), D2 (compliance) and D3 (`Bundles` table): they shape everything else.
2. Fix the outbox (D5): `SKIP LOCKED`, batching, no per-document commit, per-consumer progress. Switch to UUIDv7 (D17). Bring in TEST-2.
3. Build the staged ingestion pipeline (D4), then ING-1, CONV-1, ING-5 and ING-3.
4. Permission levels (D6), containers (D7) and the audit log (D14), before tags (LATER-1) and workflows (LATER-2).
5. S3-style storage with presigned URLs (D10, D11, D12); Solr routing (D9) and the join benchmark (D8).

## Decision log

Status: **Open**, **Decided** (with the date and the ARCHITECTURE.md row), or **Rejected** (with the reason).

| ID | Decision | Options | Recommendation | Status |
|---|---|---|---|---|
| D1 | Tenancy model | Single tenant per deployment; multi-tenant (tenant id on every row, index field, per-tenant numbering) | Decide now; multi-tenant costs most to add later | **Decided 2026-12-20:** one deployment per customer (hosted ones too: a stack per customer). No tenant id. Keep three seams so a later retrofit is mechanical: all data access through `ScriniumDbContext` (one EF global query filter), Solr queries built in `SolrSearchService`, numbering and blob keys behind `IDocumentNumberAllocator` and `IStorageService`. Revisit if a shared hosted offering becomes likely. |
| D2 | Compliance target (PHI / HIPAA or similar) | Yes: audit, encryption, retention move up; No: they stay later | Depends on the market | **Decided 2026-12-20:** yes, regulated data. Audit (D14), encryption at rest and retention (D15) move near the top. |
| D3 | `Bundles` table instead of "bundle = root sheet" (F3) | Keep root-sheet model; add `Bundles` with stable id and sheet positions | Add `Bundles` | **Decided 2026-12-20:** add a `Bundles` table. |
| D4 | Staged, asynchronous ingestion (F1) | Keep in-request; upload returns 202 and workers process | Staged pipeline before ING-1 | **Decided 2026-12-20:** staged asynchronous pipeline, before ING-1, CONV-1 and ING-5. |
| D5 | Outbox as event log with per-consumer progress, claimed with `SKIP LOCKED` (F2) | Keep work queue; event log + checkpoints; external broker | Event log in PostgreSQL | **Decided 2026-12-20:** event log in PostgreSQL with per-consumer progress, `SKIP LOCKED` claims, batching and `commitWithin`. |
| D6 | Permission levels (F4) | Read only; read / write / delete / manage ACL | Add levels | **Decided 2026-12-20:** Read / Write / Delete / Manage; only Read tokens indexed. |
| D7 | Containers with ACL inheritance (F4) | Per-bundle ACLs only; cabinets / libraries / workspaces | Add containers | **Decided 2026-12-20:** one level of containers; bundles inherit the container's ACL, with optional per-bundle overrides. **Revised 2026-12-21 (SEARCH-7 discussion): no containers.** Customers organize with free-form tags; a bundle has many tags and several departments at once. Default access at upload comes from tags named in the upload or a system default tag; tag rules add (rarely restrict) ACL entries on events the customer picks (`TagAdded`, `TagRemoved`), never retroactively; retention comes from tags; delegated administration through rights per tag. See `docs/ARCHITECTURE.md` "Decided changes" (SEC-5). |
| D8 | How Solr filters by ACL (F4) | Join to root/bundle (today); tokens on every sheet; container ids | Benchmark at about 10M sheets, then decide | **Decided 2026-12-20:** benchmark at about 10M sheets (join to bundle document; container ids plus override tokens; tokens on every sheet) before building D6/D7 into search; pick from the numbers. **Decided 2026-12-21 from the 10M run ([results](benchmarks/SEARCH-7.md)): tokens copied onto every sheet (variant C).** The bundle join costs about 300 ms per search at that size; C is the fastest plain filter, and with D7 revised ACL changes are per bundle (1 to 10 sheets re-indexed). Built by SEC-2. |
| D9 | Solr document id and routing for sharding (F5) | Plain sheet id; `bundleId!sheetId` with compositeId routing | Routed ids, with D3 | **Decided 2026-12-20:** Solr id `bundleId!sheetId` with compositeId routing, built with D3. |
| D10 | Storage API (F6) | SeaweedFS filer HTTP; S3 API (SeaweedFS S3 gateway, any S3 store) | S3 API | **Decided 2026-12-20:** S3 API; SeaweedFS stays the default through its S3 gateway, with `AWSSDK.S3` as the client (see Package approvals). |
| D11 | Rendition delivery (F6) | Stream through API; short-lived signed URLs | Signed URLs, or a lean authorize query | **Decided 2026-12-20:** short-lived signed URLs, issued after one access check. The audit log (D14) records each URL issued, not each fetch. **Replaced 2026-12-24 (STOR-2):** streamed through the API with one lean authorize query. |
| D12 | Upload size and resumable uploads (F6) | 50 MB single request; resumable (tus or S3 multipart) | Resumable, higher limit | **Decided 2026-12-20:** resumable uploads (S3 multipart or tus), configurable limit around 2 GB, never buffered whole by the API. |
| D13 | Document versioning (F7) | None; versions per bundle or per source file | Design with D3 | **Decided 2026-12-20:** numbered bundle versions, each an ordered snapshot of sheets; search indexes the current version. |
| D14 | Audit trail (F7) | None; append-only audit log fed by events | Add; required if D2 is yes | **Decided 2026-12-20:** reads and changes: views (signed URL issued), downloads, searches, uploads, changes, ACL changes, deletes; who, when, what, from where; append-only, fed by the event log (D5), queryable and exportable by admins. *(Since STOR-2, views are recorded when the API serves them, not when a URL is issued.)* |
| D15 | Deletion, retention and legal hold (F7) | Hard delete only (ISSUE-3); soft delete + retention policies + holds | Design with D3 | **Decided 2026-12-20:** soft delete (recoverable for a set number of days), then purge across PostgreSQL, Solr and blobs; retention policies per container (D7); legal hold blocks any purge. **Revised 2026-12-21 with D7:** retention comes from tags; which period wins when tags disagree is open (usually the longest). |
| D16 | Web client technology (LATER-3) | Avalonia WASM; native web front end reusing `Scrinium.Client` | Depends on how central the web client is | **Deferred 2026-12-20:** desktop first; decide before LATER-3 starts. Keep view models free of Avalonia (already the case). |
| D17 | UUIDv7 ids (F8) | `Guid.NewGuid()`; `Guid.CreateVersion7()` | UUIDv7 | **Decided 2026-12-20:** `Guid.CreateVersion7()` behind an `IIdGenerator` (with ISSUE-5). |
| D18 | Preview rendition (ING-1) | Pre-render; render lazily (RENDER-1); drop | Lazy or drop | **Decided 2026-12-20:** render previews lazily through RENDER-1, not at upload. |
| D19 | Per-page PDF viewing copies (ING-1) | Keep; measure first; view ranges of the original | Measure in the ING-1 spike | **Decided 2026-12-20:** measure per-page PDF storage in the ING-1 spike before committing to single-page viewing copies. |
| D20 | Group tokens and membership (F4) | Names from JWT claims; stable ids from claims; server-side resolution, cached | Stable ids; server-side when groups are many | **Decided 2026-12-20:** stored tokens use stable group ids (`dept_<group id>`), never names. Where membership comes from (JWT claims or a cached server-side lookup) sits behind one interface, so switching later changes no stored ACL or index data. Use claims if Keycloak can put group ids in the token without a custom mapper; otherwise look them up server-side from the start (check in the spec). |

## Package approvals

Approved by the user on 2026-12-20, for the work these decisions create. Pin each version when it's added, add its notices to `third-party/` (LIC-3), and stop on any `NU1901`–`NU1904` warning as AGENTS.md says.

| Package | License | For | Notes |
|---|---|---|---|
| `AWSSDK.S3` (brings `AWSSDK.Core`) | Apache 2.0 | D10 S3 storage, D12 multipart uploads; production code | For S3-compatible stores set `ServiceURL` and `ForcePathStyle`, and set `RequestChecksumCalculation` and `ResponseChecksumValidation` to `WHEN_REQUIRED` (the SDK's default checksums are rejected by some S3-compatible stores). Verify against the SeaweedFS S3 gateway first. |
| `Testcontainers`, `Testcontainers.PostgreSql` | MIT | TEST-2 integration tests against real PostgreSQL, Solr and SeaweedFS; test code only | Solr and SeaweedFS use the generic container builder with the images pinned in `docker-compose.yml`. With Podman, point `DOCKER_HOST` at the Podman socket; the Ryuk cleanup container may need `TESTCONTAINERS_RYUK_DISABLED=true`. Put these tests in their own project so the existing test projects keep running without containers. |
| `Microsoft.AspNetCore.Mvc.Testing` | MIT | TEST-1 API endpoint tests; test code only | In-memory test server. |
| `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Instrumentation.Http`, `OpenTelemetry.Exporter.OpenTelemetryProtocol` | Apache 2.0 | OPS-3 tracing and metrics in the API, Worker and processing workers | Exports OTLP, so each customer chooses the backend. Health checks use ASP.NET Core's built-in API; rate limiting, CORS and forwarded headers are built in too. |
| `Microsoft.Extensions.Http.Resilience` (brings Polly) | MIT (Polly BSD-3) | Retries, timeouts and circuit breakers on typed `HttpClient`s (Solr, S3, Tika, Gotenberg, Keycloak) | `--version 10.*`, like the other `Microsoft.Extensions.*` packages. |
| `PDFtoImage` (brings `SkiaSharp` and `bblanchon.PDFium.*` natives) | MIT (PDFium BSD-3/Apache 2.0) | ING-1 rendering of PDF pages to thumbnails and previews | Processing worker project only (ARCH-3), never the API. |
| `PDFsharp` | MIT | ING-1 single-page viewing copies and lossless image wrapping; ASM-2 whole-bundle PDFs | Processing worker (and ASM-2's assembler). |
| `SkiaSharp`, `BitMiracle.LibTiff.NET` | MIT, BSD-3 | ING-1 JPEG/PNG decoding and thumbnails (SkiaSharp); TIFF frames (LibTiff.NET, since Skia can't read TIFF) | Processing worker project only. |
| `ZXingCpp` (brings the native zxing-cpp) | Apache 2.0 | ING-8 barcode reading | Approved by the user 2026-12-26 after a spike (`docs/benchmarks/ING-8.md`). `Scrinium.Ingestion`, run only in the processing worker's child process; the dev tools and tests may draw synthetic barcodes with it. |
| CycloneDX .NET tool (`CycloneDX`, a dotnet tool) | Apache 2.0 | OPS-2 SBOM per release | Installed as a local tool in `dotnet-tools.json`; pdf.js added as a manual component. |
| Apache Tika image with Tesseract (container, not a package) | Apache 2.0 | ING-3 OCR of pages without a text layer | The Tika variant that includes Tesseract, with the needed language packs; pinned like the other images. Confirm speed and quality in the ING-3 spike. |

S3 resumable uploads (STOR-3) use S3 multipart with presigned URLs through `AWSSDK.S3`: no extra package.

**Deferred:** the workflow engine (LATER-2: Elsa or our own rules on the event log, decided when LATER-2 is specced); `System.Security.Cryptography.ProtectedData` for UI-8 (decided if UI-8 is picked up); the web client framework (D16).

**Ruled out for license reasons:** MuPDF, Ghostscript and OCRmyPDF (Ghostscript dependency) and iText (AGPL); QuestPDF and ImageSharp (paid licenses for many commercial uses).

Not approved: the Minio .NET SDK, a hand-written SigV4 client, tusdotnet, Docnet.Core, PdfPig, NetVips, Magick.NET, the Xabaril health check packages, and `Microsoft.EntityFrameworkCore.Sqlite` for Infrastructure.Tests (ISSUE-6 dropped).