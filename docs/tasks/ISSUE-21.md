# ISSUE-21: Index updates survive an OpenSearch outage and large bulk edits

**PLAN item:** ISSUE-21. **Status:** ready (the five decisions confirmed by the user 2026-12-30).

**Goal:** No search index update is given up on because OpenSearch was unreachable, or because many large documents changed at once.

**Why** (backend review with the user, 2026-12-30):
- **Outages.** Every failed delivery counts as one of 5 attempts (`OutboxDispatcher.MaxAttempts`), and nothing spaces them out. From reading the code, a single edit is dead after roughly a minute and a half of outage, and then waits for an admin's retry.
- **Bulk edits.** The indexer takes one advisory lock per sheet and per bundle. On PostgreSQL 19 with the dev settings (`max_locks_per_transaction` 128, 100 connections), one transaction could take 16,000 locks; 20,000 failed with "out of shared memory". A batch of 100 changed bundles averaging 200 sheets needs about 20,000, and every message in it then fails.
- **Batch size.** A batch is limited to 100 messages, not by content. One status change on a 2,000-page bundle was a 12.4 MiB `_bulk` request (about 2,000 characters a page), so 100 of them would load over 1 GiB. OpenSearch refuses requests above 100 MB by default.

## Decisions (confirmed by the user 2026-12-30)

1. **An outage never uses up an attempt.** The deliveries are released unchanged and the indexer pauses: 5 seconds, doubling to 1 minute, until an update succeeds. After a long outage, changes can therefore take up to a minute to start flowing again.
2. **Real failures are spaced out:** 10 seconds, doubling, as `IngestionRetry` does. The limit stays 5 attempts, so a change OpenSearch refuses is reported as failed after about 2.5 minutes, not within seconds.
3. **One lock per bundle, none per sheet.**
4. **At most 2,000 sheets per batch.** The oldest message's bundles are always taken, whatever their size; bundles beyond the limit wait for the next batch, which starts at once.
5. **At most 10 MiB per `_bulk` request.** A single larger document is sent alone.

## Design

**Telling an outage from a refusal**
- `OpenSearchSearchService.UpdateAsync` throws a new `SearchUnavailableException` (Core) for: no connection, a timeout, an open circuit, 408, 429, 502, 503 and 504, and for `_bulk` items answered 429 or 503. Everything else stays a failure.
- **A document that always times out must not stop the queue.** After any of these except 429, the consumer asks OpenSearch for a sign of life. If it answers, the parts are sent one at a time as today, and a part that still fails counts as an attempt. If it doesn't, nothing more is sent.
- 429 means overloaded or a full disk, so it always counts as an outage.

**Outbox**
- `DeliveryOutcome` gets a third result, *postponed*: the lease is released, with no attempt and no error recorded. It is used for outages and for bundles over the batch limit.
- `OutboxDeliveries.NotBefore` (nullable) is set when a delivery fails. The claim SQL skips rows that aren't due. An admin's dead letter retry clears it.
- The pause is an `IOutboxConsumerGate` for the search indexer, held in memory by each Worker. A `NOTIFY` doesn't end it. Other consumers keep running.
- `DispatchBatchAsync` reports more work waiting when bundles were postponed for size, and not after an outage.

**Locks**
- `SearchIndexConsumer` and `SearchIndexRebuildRunner` lock bundle ids only, and must change together.
- This is safe because every index document belongs to one bundle, and its id starts with the bundle's.
- **The case to get right:** a sheet can move to a bundle outside the locked set between finding its bundle and taking the locks. The indexer then removes its document from the locked old bundle and doesn't write it under the new one. The move wrote its own events in the same transaction, and those index it.

## Done when

- **Outage** (unit tests, `FakeTimeProvider`): an unreachable OpenSearch leaves `Attempts` unchanged for every message, the indexer claims nothing until the pause ends, the pause doubles to 1 minute, and a success resets it.
- **Refusal:** a rejected document fails alone, waits 10, 20, 40, then 80 seconds, and is dead after 5 attempts. A document that times out while OpenSearch answers also ends up dead, and the others are indexed.
- **Batch limits:** bundles over 2,000 sheets in total are postponed without an attempt, a single larger bundle is still indexed, and no `_bulk` body exceeds 10 MiB unless it holds one document.
- **Container tests:**
  - A delivery isn't claimed before `NotBefore`, and an admin's retry makes it claimable at once.
  - 100 bundles of 250 sheets, all changed, are indexed with no failed delivery. Today's code must fail this test first.
  - Two Workers with the same bundle still take turns, and a sheet moved between the first read and the lock ends up only under its new bundle.
  - A rebuild running beside the indexer still gives the same entries.
- **Tried by hand on the dev stack:** stop OpenSearch, change a status, wait 5 minutes, start OpenSearch. The change becomes searchable without an admin, with no dead letters.
- `docs/ARCHITECTURE.md` updated: "Transactional outbox as an event log" (ordered index writes), the Worker's entry under "Components", and the glossary (Outbox message, Dead letter).
- Definition of done in AGENTS.md passes, including `.\docker\container-tests.ps1`.

**Files:** `src/Scrinium.Infrastructure/Outbox/`, `src/Scrinium.Infrastructure/Persistence/` (`OutboxRepository`, `OutboxAdminRepository`, model, the latest migration), `src/Scrinium.Infrastructure/Search/` (`OpenSearchSearchService`, `OpenSearchBulk`, `SearchIndexRebuildRunner`), `src/Scrinium.Worker/Handlers/`, `src/Scrinium.Core/` (`DeliveryOutcome`, `OutboxDelivery`, `IOutboxRepository`, the exception), and their tests. This is more than the usual 5 files; build it in two slices: first outages and retries, then locks and batch limits.

**Out of scope:**
- What the index holds. Page entries keep the bundle's fields and access tokens (decided by the user 2026-12-30).
- Writing the bundle entry once per upload, faster page numbers, and ISSUE-19.
- Replacing the locks with versions (ISSUE-15). The transaction still stays open during the `_bulk` request.
- PostgreSQL settings, new packages, and desktop or admin UI changes.

**Dev stack:** reset it (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`). The new column is in the latest existing migration, not in one of its own (decided by the user 2026-12-30: no new migrations during development).
