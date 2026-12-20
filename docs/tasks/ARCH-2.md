# ARCH-2: Bundles table (with ARCH-1d, per-bundle ordering of index writes)

**PLAN item:** Roadmap §1 "Architecture foundations", ARCH-2 (decisions D3, D9; absorbs ISSUE-9) and ARCH-1d. **Status:** ready. Written 2026-12-20 and approved by the user the same day with every recommendation in "Review decisions" below; the user asked for all three steps in one session.

**Goal:** A bundle is its own row with a stable id that holds the document number and the ACL. Sheets point at it and have a sparse `Position`, so moving a sheet touches one row and any page, page 1 included, can be promoted. Two uploads appending to one bundle can't collide. Solr indexes one bundle document per bundle, which carries the ACL; sheets join to it on `bundle_id`. Solr ids are `bundleId!sheetId`, and two Workers can no longer write a sheet's old state over its new state.

**Why it is split:** the whole change is about 45 files. As with ARCH-1, one design is built in three steps. Each step is its own `implement ARCH-2a` / `2b` / `2c` conversation, ends with the Definition of done passing (container tests included: every step touches persistence or Solr), and leaves the system working. PLAN.md gets three lines, ARCH-2a, ARCH-2b and ARCH-2c, that point here. ARCH-1d becomes ARCH-2c. 2a is still large (about 35 files), because the schema, the services, the Solr mapping and the API all change shape together. Splitting it further would leave a broken build or mean writing adapter code that gets thrown away.

## Decisions already made (don't revisit)

- **Development phase: no data migration** (AGENTS.md). The EF migration drops and recreates what it needs. The Solr schema changes. After 2a and after 2b, reset the dev stack with `.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`. Say so in the task's notes.
- **`Bundle` (Core model, new `Bundles` table).**
  - `Id` (UUIDv7 from `IIdGenerator`).
  - `DocumentNumber` (long, required, unique; from the existing `DocumentNumbers` sequence through `IDocumentNumberAllocator`; never reused).
  - `CreatedAt` and `UpdatedAt` from `TimeProvider`.
  - `CreatedBy` (the uploader's subject, max 255, as `Sheet.UploadedBy`).
  - `AllowedAccessTokens`, loaded from `Acls` by the repository and not stored on the row (as `Sheet` does today).
  - `UpdatedAt` changes when a sheet is added to the bundle or moved in or out of it.
  - Factory `Bundle.Create(id, documentNumber, createdAt, createdBy)`, which validates like `Sheet.CreateRoot` does today.
  - No `Status` column yet: see question 4.
- **`Sheet` loses the hierarchy.** `ParentSheetId`, `SequenceNumber`, `DocumentNumber`, `AllowedAccessTokens`, `IsRoot`, `IsChild`, `RootId`, `CreateRoot`, `CreateChild`, `Promote`, `Demote` and `MoveTo` are removed. Added:
  - `BundleId`: required, FK to `Bundles`, `Restrict`.
  - `Position`: `long`, unique together with `BundleId`.
  - `Sheet.Create(id, bundleId, position, sourceFileId, sourceIndex, uploadedAt, uploadedBy)`.
  - `MoveTo(Identity bundleId, long position)`.
  
  Every sheet of a bundle is equal: "page 1" is just the sheet with the lowest position. `UploadedAt` and `UploadedBy` become required (no old rows to allow for).
- **Sparse positions, pure logic in Core.** `SheetPositions` (static, like `UploadValidator`):
  - `Step` = 1024.
  - `First` = 1024.
  - `After(long last)` = `last + Step`.
  
  Appending (upload or move in) takes `max(Position) + Step` under the bundle lock (below). Nothing closes gaps: when a sheet leaves, the other sheets keep their positions. Reordering inside a bundle (midpoint between neighbours, renumber when there's no gap) is **out of scope**: it comes with API-1.
- **ACL rows belong to bundles.** `Acl.ResourceId` is a bundle id, with an FK to `Bundles` and cascade delete. `IAclRepository` keeps its shape; its doc comments say "bundle". The unique index on (`ResourceId`, `PrincipalToken`) stays with SEC-1.
- **`IBundleRepository` (new):**
  - `GetByIdAsync` (with tokens)
  - `GetByIdsAsync`
  - `AddAsync`
  - `UpdateAsync`
  - `DeleteAsync`
  - `LockAsync(Identity id, ct)`
  - `GetNextPositionAsync(Identity id, ct)`
  
  `LockAsync` runs `SELECT "Id" FROM "Bundles" WHERE "Id" = @id FOR UPDATE` on PostgreSQL (a raw string literal with a parameter) inside the caller's transaction. On SQLite it reads the row without a lock: SQLite serializes writers anyway. It throws `KeyNotFoundException` for an unknown id. `ISheetRepository` drops `GetChildrenAsync`, `HasChildrenAsync` and `GetNextSequenceNumberAsync` and gains:
  - `GetByBundleAsync(bundleId)`, ordered by position
  - `CountInBundleAsync(bundleId)`
  - `GetPageNumbersAsync(sheetIds)`, which returns each sheet's 1-based rank by position within its bundle
- **Concurrent appends lock the bundle row (was ISSUE-9).** The rule: whoever adds a sheet to a bundle, or moves one into or out of it, first calls `LockAsync` on it in the same transaction, and only then reads the next position. A move that touches two bundles locks them in ascending id order, so two opposite moves can't deadlock. The unique index (`BundleId`, `Position`) is the backstop.
- **Ingestion.**
  - A new upload creates one `Bundle`: document number, ACL rows from the caller's tokens, `CreatedBy`. Every page becomes a sheet at `First`, `First + Step`, …. No page is special any more.
  - An upload into an existing bundle (`bundleId` given): lock the bundle, check access against the bundle's tokens (an unknown or forbidden bundle is "not found", as today), then append.
  - Outbox: one `SheetIndexed` per sheet as today, plus one `BundleIndexed` when a bundle is created.
- **Promote and move (`ISheetHierarchyService`, name kept so no files are renamed).**
  - `Task<Identity> PromoteAsync(sheetId, tokens, ct)` creates a new bundle: new document number, a copy of the old bundle's ACL, `CreatedBy` = the sheet's `UploadedBy`. It moves the sheet there at `First` and returns the new bundle id. No other sheet changes. Errors:
    - an unknown sheet throws `KeyNotFoundException`
    - no access throws `UnauthorizedAccessException`
    - the only sheet of its bundle throws `InvalidOperationException` (see question 3)
  - `MoveToBundleAsync(sheetId, targetBundleId, tokens, ct)` replaces `DemoteAsync`. It appends the sheet to the target, and the caller needs access to both bundles. Errors:
    - an unknown sheet or bundle throws `KeyNotFoundException`
    - no access throws `UnauthorizedAccessException`
    - the sheet is already in that bundle: throws `ArgumentException`
    
    If the source bundle is left empty, it is deleted in the same transaction: its ACL rows go by cascade, its number is retired, and a `BundleIndexed` event removes its bundle document. A move that empties a bundle is how two bundles are merged, page by page. Moving a whole bundle in one call is out of scope.
  - Each operation writes `SheetIndexed` for the moved sheet only, and `BundleIndexed` for each bundle created or deleted.
- **`BundleReader`.**
  - `GetSheetsAsync(bundleId)` checks the bundle's tokens and returns its sheets by position.
  - `OpenRenditionAsync(sheetId)` checks the tokens of the sheet's bundle.
  - Behaviour toward callers is unchanged: no access means "not found".
- **API and client rename "root" to "bundle" and show page numbers, not positions.**
  - `SheetSearchHit`, `SearchHitResponse` and the client's `SearchHit` replace `RootId` with `BundleId` and `SequenceNumber` with `PageNumber` (1-based).
  - `BundleSheetResponse` and the client's `BundleSheet` replace `SequenceNumber` with `PageNumber`.
  - The search endpoint fills `PageNumber` with one `GetPageNumbersAsync` call per result page, not one per hit (see question 2). Search already filtered by access, so no access check is needed.
  - `SearchResultItem` shows "Page {PageNumber}".
  - The desktop UI doesn't change otherwise. JSON field names change: no compatibility needed (development phase).
- **Solr: a bundle document and the join on `bundle_id`** (2a).
  - Bundle document:
    - `doc_type` = `bundle`
    - `bundle_id`
    - `doc_number`
    - `allowed_access_tokens`
    - `created_at`
  - Sheet document:
    - `bundle_id` replaces `root_id`
    - `position` (`plong`) replaces `sequence_number`
    - `is_root` goes
    - sheets carry no tokens
    - `doc_number` stays on every sheet: it never changes for a bundle, and a search by number then needs no join
  - The access filter becomes `{!join from=bundle_id to=bundle_id}allowed_access_tokens:("a" OR "b")`. Only bundle documents have tokens, so it matches the sheets of permitted bundles. The existing `doc_type:sheet` filter keeps bundle documents out of hits.
  - The collapse is on `bundle_id` with `sort='score desc,position asc'`, and the tie-break sort is on `bundle_id`.
  - `SolrBundleDocument` (new, beside `SolrSheetDocument`) maps a bundle.
- **Indexing is still state-based.**
  - New message type `BundleIndexed` (payload `ForEntity(bundleId)`), subscribed by `search-indexer`.
  - `SearchIndexConsumer` collects the sheet ids and bundle ids of a batch and loads both with one query each. Anything that exists is upserted; anything missing is deleted.
  - A sheet document needs its bundle's document number, so the bundles of the batch's sheets are loaded in the same query as the bundle ids.
  - `ISearchService.UpdateSheetsAsync` becomes `UpdateAsync(SearchIndexBatch batch, ct)`. `SearchIndexBatch` is a record with sheet upserts, bundle upserts and deletes. It still sends at most two requests with `commitWithin`, and the one-at-a-time retry stays.
  - The rebuild (SEARCH-3) also queues `BundleIndexed` for every bundle (`AddIndexMessagesForAllAsync` replaces `AddSheetIndexMessagesForAllSheetsAsync`).
- **compositeId ids** (2b, D9).
  - A sheet document's id is `{bundleId}!{sheetId}`. A bundle document's id is `{bundleId}!bundle`.
  - A new `sheet_id` field (string) holds the sheet id, and hits read it instead of `id`.
  - The dev core is standalone (not SolrCloud), so the router has nothing to do yet. The ids are ready for sharding later, with no redesign.
  - Because a move changes a sheet's id, its old document must be deleted:
    - `SheetIndexed` and `SheetRemoved` payloads carry the bundle id the sheet had when the event was written: `OutboxPayload.ForSheet(sheetId, bundleId)` and `TryReadSheet`.
    - For each event whose bundle differs from the sheet's current bundle, or whose sheet no longer exists, the consumer deletes `{eventBundleId}!{sheetId}`.
    - The upsert still comes from current state. The hint is used only to find stale ids.
    - `SheetRemoved` has no producer yet (RET-1), but its payload shape changes now.
- **Per-entity ordering of index writes** (2c, closes ARCH-1d; see question 1). The consumer serializes per entity in PostgreSQL. Holding the lock while writing makes Solr receive one entity's writes in the order its state was read.
  - New Core interface `IIndexWriteLock`: `Task<IAsyncDisposable> AcquireAsync(IReadOnlyCollection<Identity> keys, CancellationToken)`.
  - The keys are the batch's sheet ids and bundle ids.
  - The PostgreSQL implementation opens a transaction and takes `pg_advisory_xact_lock` on each key, in ascending order of a stable 64-bit hash of the key, so two Workers can't deadlock.
    - The hash comes from the GUID's bytes, computed in C#: not `GetHashCode`, and not `hashtext`.
    - A hash collision only makes Workers wait unnecessarily, which is harmless.
  - The consumer takes the lock before it loads state and releases it after the Solr update returns (the one-at-a-time retry included).
  - A second Worker with an overlapping batch waits, then reads the newer state.
  - The SQLite and test implementations take no locks.
  - The lease (2 minutes) is far longer than one batch's Solr call, so a waiting Worker doesn't lose its claim. If Solr hangs past the lease, the delivery-completion check from ARCH-1 drops the late result.

## Steps

### ARCH-2a: Bundles table, sheets with positions, bundle document in Solr

**Done when:**
- `Bundle`, `SheetPositions` and `IBundleRepository` (with `BundleRepository`) exist. `Sheet` has `BundleId`, `Position` and `MoveTo`, and the hierarchy members listed above are gone. The EF mapping has:
  - FKs `Sheet` → `Bundle` (`Restrict`) and `Acl` → `Bundle` (cascade)
  - unique (`BundleId`, `Position`)
  - unique `Bundles.DocumentNumber`
  
  The migration `BundlesTable` is generated.
- Ingestion, `SheetHierarchyService` (`PromoteAsync` returns the new bundle id; `MoveToBundleAsync` replaces `DemoteAsync`) and `BundleReader` work as described. Every append and move locks its bundles.
- Solr has the bundle document, `bundle_id`, `position` and the join on `bundle_id`, through `BundleIndexed`, `SolrBundleDocument`, `SearchIndexBatch` and the updated rebuild. Solr ids are still the bare sheet id and bundle id in this step.
- API and client use `BundleId` and `PageNumber`, and the search endpoint fills page numbers with one query.
- `docs/ARCHITECTURE.md` (the two "Changing (D3…)" rows become current decisions, and the glossary gains Bundle and Position) and `INGESTION.md` §4 describe bundles and positions.
- Tests:
  - `BundleTests` (Core): `Create` validates the number, creator and id.
  - `SheetTests`: `Create` validates; `MoveTo` sets the bundle and position. The root and child tests are replaced.
  - `SheetPositionsTests`: `First`; `After`.
  - `BundleRepositoryTests` (SQLite): add or get with tokens; delete cascades ACL rows; `GetNextPositionAsync` on an empty bundle returns `First`, and on a bundle with sheets returns max + `Step`; `LockAsync` on an unknown id throws.
  - `SheetRepositoryTests`: `GetByBundleAsync` orders by position; `GetPageNumbersAsync` ranks across gaps and across two bundles; a duplicate (`BundleId`, `Position`) is rejected.
  - `DocumentIngestionIntegrationTests`:
    - a new upload makes one bundle with ACL rows, sheets at 1024, 2048, …, one `SheetIndexed` per sheet and one `BundleIndexed`
    - an append continues after the last position
    - an append to a forbidden or unknown bundle is "not found"
  - `SheetHierarchyServiceTests`:
    - promoting page 1 works
    - promoting a middle page leaves the others' positions alone
    - promoting the only sheet throws
    - promote copies the ACL
    - a move appends to the target
    - a move that empties the source deletes it, writes `BundleIndexed` and removes its ACL rows
    - a move into the same bundle throws
    - no access to either bundle throws
    - each operation writes events only for the moved sheet and the bundles created or deleted
  - `BundleReaderTests`: sheets by position; access through the bundle's ACL for a bundle and for a rendition.
  - `SolrBundleDocumentTests`; `SolrSheetDocumentTests` (`bundle_id`, `position`, no tokens, no `is_root`); `SolrQueryTests` (bundle join filter); `SolrSearchServiceTests` (collapse and sort on `bundle_id`; `UpdateAsync` sends bundle upserts and deletes in the same two requests).
  - `SearchIndexConsumerTests`:
    - `BundleIndexed` for an existing bundle upserts it, and for a missing one deletes it
    - one batch mixing sheet and bundle events loads each kind once
  - `SearchEndpointTests`: `PageNumber` filled, one lookup per page. `BundleEndpointTests`: `PageNumber`.
  - `SearchResultItemTests`: "Page N" from `PageNumber`.
  - Container tests:
    - `RepositoryTests`: two concurrent appends to one bundle on real PostgreSQL both commit with distinct positions; two opposite moves don't deadlock (with a time limit).
    - `DocumentIngestionTests` adapted.
    - `SolrSearchTests`: a sheet is found only through its bundle document's tokens; an ACL change on the bundle document hides all its sheets with no sheet re-indexed; collapse gives one hit per bundle with the lowest position on a tie.
  - The UI live check passes: search hits show "Page N", and the viewer opens a bundle. Look at its screenshots.

### ARCH-2b: compositeId ids and stale-id deletes

**Done when:**
- Sheet documents are `{bundleId}!{sheetId}` with a `sheet_id` field, bundle documents are `{bundleId}!bundle`, and search reads `sheet_id`.
- `OutboxPayload.ForSheet` and `TryReadSheet` exist; every `SheetIndexed` producer passes the sheet's bundle id at write time.
- The consumer deletes the stale id of a moved or removed sheet as described.
- Tests:
  - `OutboxPayloadTests`: round trip; a payload without a bundle id fails to read.
  - `SolrSheetDocumentTests` and `SolrBundleDocumentTests`: ids and `sheet_id`.
  - `SearchIndexConsumerTests`:
    - a moved sheet is upserted under its new id, and its old id is deleted
    - an event whose bundle equals the current bundle deletes nothing
    - a missing sheet's id is deleted from the event's bundle
    - two moves of one sheet in one batch delete both old ids and upsert once
  - `SolrSearchServiceTests`: hits map `sheet_id`.
  - Container test `SolrSearchTests`: after a move, a search finds the sheet once, in its new bundle.
  - The UI live check passes.

### ARCH-2c: Per-entity ordering of index writes (ARCH-1d)

**Done when:**
- `IIndexWriteLock` exists, with a PostgreSQL implementation (advisory transaction locks in hash order) and a no-op implementation for SQLite and tests, registered in the Worker. `SearchIndexConsumer` holds the lock from loading state until the Solr update returns.
- `docs/ARCHITECTURE.md` replaces the "out-of-date writes across Workers are accepted" note with the new rule.
- Tests:
  - `SearchIndexConsumerTests` (Moq `IIndexWriteLock`): the lock is acquired with the batch's sheet and bundle ids before the repositories are read, and released after `UpdateAsync`, even when it throws.
  - `IndexWriteLockKeyTests`: the hash is stable for a given GUID, and keys are sorted by it.
  - Container test `IndexWriteLockTests`: a second acquirer with an overlapping key waits until the first disposes; one with disjoint keys doesn't wait; two acquirers with the same keys in opposite order don't deadlock (with a time limit).

**Files (all steps):** Core `Models/` (`Bundle`, `Sheet`, `SheetSearchHit`, `BundleSheets`, `SheetIndexEntry`), `Interfaces/` (`IBundleRepository`, `ISheetRepository`, `IAclRepository`, `ISheetHierarchyService`, `IBundleReader`, `ISearchService`, `IOutboxRepository`, `IIndexWriteLock`), `Ingestion/SheetPositions.cs`, `Constants/OutboxMessageTypes.cs`, `Outbox/` (`OutboxSubscriptions`, `OutboxPayload`). Infrastructure `Persistence/` (context, migration, `BundleRepository`, `SheetRepository`, `AclRepository`, `OutboxRepository`), `Services/` (ingestion, hierarchy, reader), `Search/` (Solr mapping, query, schema, service, rebuild), `Outbox/` (lock). Worker `Handlers/SearchIndexConsumer.cs`, `Program.cs`. API `Endpoints/`. Client `Api/`, `ViewModels/SearchResultItem.cs`, `MainWindowViewModel.cs`. `Scrinium.Desktop.LiveCheck/LiveUpload.cs`. Matching test projects. Docs: `docs/ARCHITECTURE.md`, `INGESTION.md`, `PLAN.md`. Copy: repository → `OutboxRepository.cs`, pure logic → `UploadValidator.cs`, container tests → `OutboxClaimTests.cs` and `SolrSearchTests.cs`.

**Out of scope:**
- Reordering inside a bundle, and moving a whole bundle in one call (both with API-1).
- Promote and move endpoints (API-1).
- Permission levels (SEC-1); containers (SEC-2).
- Bundle status (ARCH-3, question 4); tags, metadata and versions on the bundle (ING-2, DOC-3).
- Delete of sheets or bundles by users (RET-1).
- SolrCloud and sharding.
- No new packages.

## Review decisions (2026-12-20)

The user accepted every recommendation:

1. **ARCH-1d:** per-entity advisory locks held by the consumer from reading state until the Solr write returns (ARCH-2c).
2. **Page numbers:** the search endpoint looks up the page numbers of one result page in one PostgreSQL query.
3. **Promoting the only sheet of a bundle** throws `InvalidOperationException`.
4. **Bundle status** is added with ARCH-3, not now.
5. **Split** into ARCH-2a, 2b and 2c; ARCH-1d is ARCH-2c.
