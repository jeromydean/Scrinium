# ARCH-1: Outbox as an event log

**PLAN item:** Roadmap §1 "Architecture foundations", ARCH-1 (decision D5; absorbs ISSUE-4). **Status:** done 2026-12-20 (ARCH-1a, 1b, 1c; see `docs/HISTORY.md`). Written and approved by the user 2026-12-20 with the recommendations below.

**Goal:** Several Workers can process the outbox at once without handling the same delivery twice. Each consumer (the search indexer now; audit and workflows later) has its own progress on every event. A 300-page upload is searchable in seconds instead of minutes. The outbox table no longer grows without limit, and events that keep failing are visible instead of silently parked.

**Why it is split:** the PLAN line is about 25 files, far over the template's "about 5 files" per task. The spec is one design, built in three steps. Each step is its own `implement ARCH-1a` / `1b` / `1c` conversation, ends with the Definition of done passing, and leaves the system working. PLAN.md has three lines, ARCH-1a, ARCH-1b and ARCH-1c, pointing here.

## Decisions already made (don't revisit)

- **Event log in PostgreSQL, no broker** (D5, `docs/ARCHITECTURE.md` "Decided changes").
- **Progress per consumer is one delivery row per consumer per event, not a checkpoint.** A checkpoint ("consumer X has seen everything up to sequence N") skips events whose transaction commits after a later sequence number has already been read. Getting that right needs transaction-id tricks. With delivery rows, `SKIP LOCKED` works for each consumer on its own, and each delivery is retried and dead-lettered on its own.
  - `OutboxMessages` becomes the immutable event: `Id`, `Type`, `Payload`, `CreatedAt`. `ProcessedAt`, `Attempts` and `LastError` move to the delivery.
  - New `OutboxDeliveries`: key (`MessageId`, `Consumer`); `Consumer` (string, max 100); `CreatedAt` (copied from the message, for ordering without a join); `Attempts`; `LastError` (max 2000, as today); `LockedUntil` (nullable); `LockedBy` (nullable, max 200); `ProcessedAt` (nullable). Foreign key to the message with cascade delete. Partial index on (`Consumer`, `CreatedAt`) `WHERE "ProcessedAt" IS NULL`.
- **Producers don't change.** They still write `new OutboxMessage(id, type, payload)` in their transaction. The constructor adds one `OutboxDelivery` per consumer, taken from a static map in Core, `OutboxSubscriptions` (`SheetIndexed` and `SheetRemoved` go to `search-indexer`). EF saves the deliveries with the message. A type missing from the map throws `ArgumentException`, so a typo can't create an event nobody reads. A type mapped to an empty list is allowed (an event kept only for the log). Adding a consumer later means adding it to the map; events written before that are not replayed to it (out of scope).
- **Claim with a lease, in one statement.** The repository runs this, with parameters (a C# raw string literal; no interpolation or concatenation):
  `UPDATE "OutboxDeliveries" SET "LockedUntil" = @until, "LockedBy" = @worker WHERE ("MessageId", "Consumer") IN (SELECT "MessageId", "Consumer" FROM "OutboxDeliveries" WHERE "Consumer" = @consumer AND "ProcessedAt" IS NULL AND "Attempts" < @maxAttempts AND ("LockedUntil" IS NULL OR "LockedUntil" < @now) ORDER BY "CreatedAt" LIMIT @batchSize FOR UPDATE SKIP LOCKED) RETURNING …`
  It then loads the claimed messages. The lease is 2 minutes by default (`Outbox:LeaseDuration`). A Worker that dies leaves its claims until they expire. `@worker` is a random id made at Worker start (machine name plus a GUID), so a log line shows which Worker held a delivery.
- **Completing a delivery checks the lease.** "Processed" and "failed" updates use `ExecuteUpdateAsync` `WHERE "LockedBy" = @worker`. If the lease expired and another Worker took the delivery, the first Worker's result is dropped. The work was idempotent, so the second Worker simply does it again. Success sets `ProcessedAt` and clears the lock. Failure increments `Attempts`, stores the error and clears the lock, so the delivery can be retried at once by any Worker.
- **Time comes from `TimeProvider`** in all new code: lease, retention, and the delivery's timestamps. `OutboxMessage.CreatedAt` keeps `DateTime.UtcNow` until ISSUE-5.
- **A consumer handles a batch.** `IOutboxConsumer` replaces `IOutboxMessageHandler`. Its members: `string Name`, and `Task<IReadOnlyList<DeliveryOutcome>> HandleBatchAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken)`. `DeliveryOutcome` is a record: message id, success, and the error text when it failed. The dispatcher claims for each registered consumer and records the outcomes. If `HandleBatchAsync` throws (other than on cancellation), every message in the batch fails with that error.
- **The search indexer works from state, not from the message type.** `SearchIndexConsumer` (Worker, replaces `SheetIndexingHandler` and `SheetRemovalHandler`) collects the sheet ids of all `SheetIndexed` and `SheetRemoved` messages in the batch. It loads what exists now and builds the Solr documents:
  - A sheet that exists is indexed.
  - A sheet that doesn't exist is deleted from the index.
  - The same sheet named twice in one batch is handled once, and every message naming it gets its outcome.
  - A sheet whose source file (or the original it was converted from) is missing fails only its own messages (as today), not the batch.
  - Invalid payloads fail only their own message.
- **Load per batch, not per message.** New repository methods:
  - `ISheetRepository.GetByIdsAsync(ids)`
  - `ISourceFileRepository.GetByIdsAsync(ids)`
  - `ISourceFileRepository.GetMetadataForFilesAsync(fileIds)`, returning metadata grouped by file id
  
  A batch then costs one query each for sheets, missing roots, files, missing originals and metadata, at most 5, whatever its size.
- **One Solr update per batch, with `commitWithin`.**
  - `ISearchService.IndexSheetAsync` and `RemoveSheetAsync` are replaced by `UpdateSheetsAsync(IReadOnlyList<SheetIndexEntry> upserts, IReadOnlyList<Identity> deletes, CancellationToken)`.
  - It sends at most two requests to `update?commitWithin=1000`: an array of documents, and `{"delete":[ids]}`. There is no `commit=true` on this path. The rebuild's reset (SEARCH-3) keeps its own explicit commit.
  - The two id sets are disjoint, so the order of the two requests doesn't matter.
- **A failing Solr update is retried one sheet at a time.** If the batch update fails and the batch held more than one sheet, the consumer sends each sheet's update on its own in the same pass. Only the sheets that still fail are recorded as failed. Without this, one document Solr rejects would push 99 good ones to `MaxAttempts`.
- **The Worker loops again at once when a batch was full.** Batch size 100 (`Outbox:BatchSize`). After a batch, if any consumer's claim came back full, the next batch starts immediately. Otherwise the Worker waits for a signal or the poll interval, 5 s as today (`Outbox:PollInterval`), whichever comes first.
- **`LISTEN/NOTIFY` for latency, behind an interface.** `IOutboxSignal.WaitAsync(TimeSpan timeout, CancellationToken)` returns when an event arrives or the timeout passes.
  - `PostgresOutboxSignal` (Infrastructure) holds one dedicated `NpgsqlConnection` that runs `LISTEN scrinium_outbox`. It reconnects after a drop, logging a warning, and falls back to polling until it is back.
  - An `AFTER INSERT ... FOR EACH STATEMENT` trigger on `OutboxDeliveries` calls `pg_notify('scrinium_outbox', '')`, created in the migration, so producers still don't change.
  - Npgsql is already a dependency through the EF provider; no new package.
- **Retention of processed events.** An event whose deliveries are all processed and whose `CreatedAt` is older than 7 days (`Outbox:Retention`) is deleted, together with its deliveries by cascade. Events with any unprocessed or dead-lettered delivery are kept. `OutboxRetention` deletes in chunks of 1,000 with `ExecuteDeleteAsync`. The Worker runs it at most once an hour, timed by `TimeProvider`. Partitioning by month is out of scope.
- **Dead letters are a view plus an alert.** A delivery with `Attempts >= MaxAttempts` (5, as today) is dead.
  - The migration creates the view `outbox_dead_letters`: message id, type, payload, consumer, attempts, last error, created at. Admins can query it with `psql`.
  - The Worker logs an `Error` the moment a delivery fails its last attempt, naming the message, type, consumer and error.
  - At each retention run, the Worker logs a `Warning` with the dead-letter count when it isn't 0.
  - A retry command is out of scope (follow-up).
- **Existing rows are migrated, not dropped.** The migration creates one `search-indexer` delivery per existing message, carrying over `ProcessedAt`, `Attempts` and `LastError`, then drops those columns from `OutboxMessages`. The dev stack's backlog survives `up.ps1`.
- **The rebuild command (SEARCH-3) keeps working unchanged.** `AddSheetIndexMessagesForAllSheetsAsync` still creates messages, and their deliveries come with them. A 1M-sheet rebuild becomes 10,000 batches instead of 100,000 polls.

## Steps

### ARCH-1a: Event log, deliveries, claiming

**Done when:**
- `OutboxDelivery` (Core model), `OutboxSubscriptions` and `DeliveryOutcome` exist. `OutboxMessage` keeps only the event fields and builds its deliveries.
- The `OutboxDeliveries` mapping, partial index and FK exist, with the migration `OutboxEventLog` (data migration as above; no trigger or view yet).
- `IOutboxRepository`:
  - `ClaimAsync(consumer, worker, batchSize, maxAttempts, lease, ct)` returns the claimed messages.
  - `CompleteAsync(consumer, worker, messageIds, ct)` and `FailAsync(consumer, worker, messageId, error, ct)` are new.
  - `GetUnprocessedAsync`, `MarkAsProcessedAsync` and `RecordFailureAsync` are removed.
- `IOutboxConsumer` replaces `IOutboxMessageHandler`. In this step one adapter consumer `SearchIndexConsumer` calls the existing per-sheet indexing logic message by message, so 1a changes no Solr behavior.
- `OutboxDispatcher` claims for each consumer and records the outcomes, logging an `Error` on the last failed attempt. `DispatchBatchAsync` returns whether any claim was full.
- `Worker` loops at once after a full batch and otherwise waits for the poll interval. Batch size, lease and poll interval come from `IOptions<OutboxOptions>`.
- Tests:
  - `OutboxMessageTests`: the constructor creates one delivery per subscribed consumer; an unknown type throws; a type with no consumers creates none.
  - `OutboxRepositoryTests` (SQLite):
    - complete with the right worker sets `ProcessedAt`; with another worker's id it changes nothing
    - fail increments `Attempts`, truncates the error and clears the lock
    - a stale worker's complete after the lease was retaken changes nothing
    - deliveries are saved with their message
  - `OutboxDispatcherTests` (Moq):
    - claims per consumer
    - outcomes recorded: success → complete, failure → fail
    - a consumer that throws fails the whole batch
    - the last attempt logs the dead-letter error (outcome-level: `FailAsync` called, no exception)
    - reports "full" when the claim filled the batch
  - `WorkerTests`: a full batch is followed by another batch without waiting (fake `TimeProvider`); a partial batch waits.
- **Not unit-testable:** the `SKIP LOCKED` claim SQL, because SQLite has no `FOR UPDATE SKIP LOCKED`. TEST-2 adds the container test. Until then, it is verified live:
  1. Against the dev stack, queue the rebuild (`rebuild-search-index`) with the normal Worker stopped.
  2. Start two Workers.
  3. Check that every delivery is processed exactly once: the sum of the Workers' "Indexed sheet" log lines equals the number of sheets, and no delivery has `Attempts > 0`.
  4. Check that `numFound` equals the number of `Sheets` rows.
  5. Check that `docker/e2e-smoke.ps1` passes.
- Definition of done in AGENTS.md passes.

**Files:**
- Core: `Models/OutboxMessage.cs`, `Models/OutboxDelivery.cs` (new), `Outbox/OutboxSubscriptions.cs` (new), `Outbox/DeliveryOutcome.cs` (new), `Interfaces/IOutboxRepository.cs`, `Interfaces/IOutboxConsumer.cs` (replaces `IOutboxMessageHandler.cs`: rename, ask first).
- Infrastructure: `Persistence/ScriniumDbContext.cs`, the migration, `Persistence/Repositories/OutboxRepository.cs`, `Outbox/OutboxDispatcher.cs`, `Outbox/OutboxOptions.cs` (new).
- Worker: `Worker.cs`, `Program.cs`, `Handlers/SearchIndexConsumer.cs`.
- Tests: the matching tests.

Copy `OutboxRepository`/`OutboxRepositoryTests` and `OutboxDispatcher`/`OutboxDispatcherTests`.

### ARCH-1b: Batched indexing

**Done when:**
- `SearchIndexConsumer` works from state on the whole batch, as decided above, and `SheetIndexingHandler` and `SheetRemovalHandler` are gone (deletion: ask first).
- The batch repository methods exist on `ISheetRepository` and `ISourceFileRepository`.
- `ISearchService.UpdateSheetsAsync` replaces `IndexSheetAsync`/`RemoveSheetAsync`. `SolrSearchService` sends at most two requests per batch to `update?commitWithin=1000`, and the select path is unchanged.
- Tests:
  - `SearchIndexConsumerTests` (Moq, replacing `SheetIndexingHandlerTests` and `SheetRemovalHandlerTests`, every existing assertion about the indexed fields kept):
    - a mixed batch → one `UpdateSheetsAsync` call with the existing sheets as upserts and the missing ones as deletes
    - a duplicate sheet in a batch → indexed once, both messages succeed
    - a missing source file or original → only that message fails
    - an invalid payload → only that message fails
    - a Solr failure → retried per sheet, and only the failing sheet's messages fail
    - a child's document number comes from its root, loaded in the same batch
  - Repository tests (SQLite) for `GetByIdsAsync` (both) and `GetMetadataForFilesAsync`: normal, empty input, unknown ids.
  - `SolrSearchServiceTests` (`RecordingHttpMessageHandler`):
    - upserts only → one request with `commitWithin=1000` and no `commit=true`
    - deletes only → one `{"delete":[…]}` request
    - both → two requests
    - neither → no request
    - a Solr error propagates
- **Live check:** upload a 300-page document (`Scrinium.DocumentGenerator`) and time until `numFound` for its root covers all its sheets: seconds, not minutes. `docker/e2e-smoke.ps1` and `docker/ui-live-check.ps1` pass.
- Definition of done in AGENTS.md passes.

**Files:**
- Worker: `Handlers/SearchIndexConsumer.cs` (and the two handlers removed).
- Core: `Interfaces/ISearchService.cs`, `ISheetRepository.cs`, `ISourceFileRepository.cs`.
- Infrastructure: `Search/Solr/SolrSearchService.cs`, `Persistence/Repositories/SheetRepository.cs`, `SourceFileRepository.cs`.
- Tests: the matching tests.

Copy `SolrSearchService`/`SolrSearchServiceTests`.

### ARCH-1c: Notify, retention, dead letters

**Done when:**
- `IOutboxSignal` exists, with `PostgresOutboxSignal` registered in the Worker. A migration adds the notify trigger and the `outbox_dead_letters` view.
- `OutboxRetention` deletes events that are fully processed and past retention, in chunks, keeping any event with an unprocessed or dead delivery. It returns the deleted count and the dead-letter count.
- The Worker:
  - waits on the signal instead of a plain delay
  - runs retention at most hourly, logging the dead-letter warning when the count isn't 0
  - keeps working by polling when the signal's connection fails
- Tests:
  - `OutboxRetentionTests` (SQLite, `FakeTimeProvider`):
    - an old, fully processed event is deleted with its deliveries
    - a recent processed event is kept
    - an old event with one unprocessed delivery is kept
    - an old dead-lettered event is kept and counted
    - more than one chunk is deleted
  - `WorkerTests`:
    - a signal wakes the loop before the poll interval
    - retention runs once per hour, not on every loop (`FakeTimeProvider`)
    - a dead-letter count above 0 logs (outcome: the retention result is passed on)
- **Live check:**
  - With the Worker idle, an upload is searchable within about 2 s, not up to 5 s.
  - Stopping and starting the Postgres container while the Worker runs: the Worker logs the reconnect and keeps indexing.
  - `select * from outbox_dead_letters` works against the dev stack.
- `docs/ARCHITECTURE.md`:
  - the "Transactional outbox" row and the D5 row describe what was built
  - the stale-write window across Workers is documented as a known limitation, fixed by ARCH-1d
  - the Worker component line mentions consumers, leases and retention
- `docker/README.md` documents the `Outbox:*` settings, running several Workers and the dead-letter view.
- Definition of done in AGENTS.md passes.

**Files:**
- Core: `Interfaces/IOutboxSignal.cs` (new).
- Infrastructure: `Outbox/PostgresOutboxSignal.cs` (new), `Outbox/OutboxRetention.cs` (new), the migration.
- Worker: `Worker.cs`, `Program.cs`.
- Docs: `docs/ARCHITECTURE.md`, `docker/README.md`.
- Tests: the matching tests.

## Out of scope

- Replaying old events to a consumer added later.
- A retry or requeue command for dead letters.
- Partitioning `OutboxMessages`.
- An admin UI or API for dead letters.
- Audit and workflow consumers (AUDIT-1, LATER-2).
- Scaling Workers automatically.
- Changing the Solr document shape or ids (ARCH-2).
- UUIDv7 and `TimeProvider` in the models (ISSUE-5).
- The container test project (TEST-2).
- New packages.

## Review decisions (2026-12-20)

The user approved the spec with these answers:

1. **Out-of-date writes across Workers: accepted for ARCH-1.** Two Workers can hold deliveries for the same sheet. If one reads the sheet, the sheet changes, and the other writes the new state first, the first one then overwrites it with the old state. ARCH-1c documents this in `docs/ARCHITECTURE.md`. The fix is the new PLAN item ARCH-1d, "per-bundle ordering of index writes", done with ARCH-2, when the bundle id becomes the natural partition key. The options for ARCH-1d: claim per entity, or Solr version constraints (a `sync_version` field from the row's `xmin` with `DocBasedVersionConstraintsProcessorFactory`).
2. **Order against TEST-2: keep the PLAN order.** The claim SQL is covered only by the two-Worker live check until TEST-2. ARCH-1a is marked done only after that check passes.
3. **The PLAN line is split** into ARCH-1a, ARCH-1b and ARCH-1c.
