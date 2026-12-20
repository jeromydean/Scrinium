# ISSUE-5: Ids and time behind boundaries (UUIDv7, `TimeProvider`)

**PLAN item:** Roadmap §1 "Architecture foundations", ISSUE-5 (decision D17). **Status:** implemented 2026-12-20. The user's "implement ISSUE-5" was taken as approval; both open questions were answered with the recommendation (remove `Identity.New()`; one time per upload).

**Goal:** Production code makes no id and reads no clock on its own. New ids come from an `IIdGenerator` that makes UUIDv7 ids (`Guid.CreateVersion7()`), so PostgreSQL's primary-key indexes fill in order instead of fragmenting at scale (D17). Every timestamp a model stores comes from `TimeProvider`, so tests can fix both.

**What is there today (checked 2026-12-20):**
- `Identity.New()` (`src/Scrinium.Core/ValueObjects/Identity.cs`) wraps `Guid.NewGuid()` (UUIDv4). Production callers: `DocumentIngestionService` (root, child sheets, source file, outbox message: 4 places), `SheetHierarchyService` (outbox message), `AclRepository.AddAsync` (ACL rows), `OutboxRepository.AddSheetIndexMessagesForAllSheetsAsync` (rebuild messages). Tests call it 176 times in 20 files.
- `OutboxMessage`'s constructor sets `CreatedAt = DateTime.UtcNow`, and copies it onto each `OutboxDelivery`. It is the only model that reads the clock: `Sheet` already takes `uploadedAt` from the caller, and `SourceFile`, `Acl` and the others store no timestamp.
- `DocumentIngestionService` and `OutboxRepository` already take `TimeProvider`. `SheetHierarchyService` and `AclRepository` don't.
- `TimeProvider.System` is registered in `src/Scrinium.API/Program.cs`, `src/Scrinium.Worker/Program.cs` and `src/Scrinium.DocumentGenerator/Program.cs`. The services above are registered there too.
- Other `Guid.NewGuid()` calls: the SeaweedFS blob key (`SeaweedFSStorageService.UploadBlobAsync`), the Worker id (`OutboxWorkerId`, diagnostic only) and the live check's run id. See Out of scope.

## Decisions already made (don't revisit)

- **UUIDv7, behind an interface** (D17, `docs/ARCHITECTURE.md`). The column type stays `uuid`, so the EF model doesn't change and `HasPendingModelChanges` must stay false. Existing UUIDv4 rows are not kept or converted: the project is in its development phase (AGENTS.md), so the dev stack is reset instead (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`). Nothing may handle a mix of v4 and v7 ids.
- **`IIdGenerator`** in `src/Scrinium.Core/Interfaces/`, public, one member: `Identity NewId();`. It returns `Identity`, not `Guid`, because every caller wants an `Identity`.
- **`UuidV7IdGenerator`** (sealed) in `src/Scrinium.Infrastructure/Ids/`. Constructor takes `TimeProvider`; `NewId()` returns `Identity.FromGuid(Guid.CreateVersion7(_timeProvider.GetUtcNow()))`. Taking the time from `TimeProvider` makes the id's timestamp part testable with `FakeTimeProvider`. Ids made in the same millisecond are unique (74 random bits) but not ordered among themselves; that is fine for index locality and nothing may rely on it. Registered as a singleton next to `TimeProvider.System` in the three `Program.cs` files.
- **`Identity.New()` is removed**, so production code can't fall back to it. In tests, replace each call mechanically with `Identity.FromGuid(Guid.NewGuid())`; no test changes what it asserts. A test that checks which id a service gave something uses the fake generator below instead.
- **Models take time as a value, not a `TimeProvider`.** Core models stay free of services. `OutboxMessage`'s two constructors gain a `DateTime createdAt` parameter after `payload`: `(id, type, payload, createdAt)` and `(id, type, payload, createdAt, subscriptions)`. It throws `ArgumentException` when `createdAt.Kind` isn't `DateTimeKind.Utc` (Npgsql would otherwise fail later, at save, far from the cause). `CreatedAt` stays a `DateTime`, as on `OutboxDelivery`.
- **Producers pass both.** Each caller gets `IIdGenerator` (and `TimeProvider` where it lacks one) by constructor injection, with `ArgumentNullException.ThrowIfNull`:
  - `DocumentIngestionService`: ids for sheets, the source file and outbox messages from `IIdGenerator`; an outbox message's `CreatedAt` is the upload's own instant (`upload.At.UtcDateTime`), so the sheets and their events carry the same time.
  - `SheetHierarchyService`: gains `IIdGenerator` and `TimeProvider`.
  - `OutboxRepository`: gains `IIdGenerator`; rebuild messages use its existing `TimeProvider`.
  - `AclRepository`: gains `IIdGenerator`.
- **A fake generator for tests,** not Moq: `SequentialIdGenerator` in `tests/Scrinium.Ingestion.Tests/` returns `00000000-0000-0000-0000-000000000001`, `…0002`, and so on, so a test can say which id each new row got. Other test projects use the real `UuidV7IdGenerator` with a `FakeTimeProvider` where they need a generator at all.

## Done when

- `IIdGenerator` and `UuidV7IdGenerator` exist and are registered in the API, the Worker and the DocumentGenerator. `UuidV7IdGeneratorTests` (in `tests/Scrinium.Infrastructure.Tests/`) cover:
  - the id's version is 7 and its variant is RFC 9562 (`Guid.Version`, `Guid.Variant`);
  - its first 48 bits are the `FakeTimeProvider`'s Unix time in milliseconds;
  - 10,000 ids at one fixed time are all distinct;
  - an id made after `FakeTimeProvider.Advance(1 ms)` sorts after the earlier one in PostgreSQL's byte order (compare `ToByteArray(bigEndian: true)`);
  - the constructor throws `ArgumentNullException` for a null `TimeProvider`.
- `Identity.New()` no longer exists, and `grep -rn "Identity.New()\|DateTime.UtcNow\|DateTime.Now" src` finds nothing.
- `OutboxMessage` takes `createdAt`. `OutboxMessageTests` cover: `CreatedAt` is the value given; each delivery's `CreatedAt` equals it; a `Local` or `Unspecified` `createdAt` throws `ArgumentException`.
- With `FakeTimeProvider` and `SequentialIdGenerator`, tests show the ids and times come from the injected boundaries:
  - `DocumentIngestionIntegrationTests`: the root, children, source file and outbox messages get the generator's ids in creation order; each outbox message's `CreatedAt` is the fake time.
  - `SheetHierarchyServiceTests`: a promote's outbox messages have the generator's ids and the fake time.
  - `OutboxRepositoryTests`: `AddSheetIndexMessagesForAllSheetsAsync` writes messages with the generator's ids and the fake time.
  - `AclRepository`: its rows get the generator's ids (new test in `tests/Scrinium.Ingestion.Tests/`, e.g. `AclRepositoryTests`, SQLite as in `OutboxRepositoryTests`).
- `HasPendingModelChanges_CurrentModel_ReturnsFalse` still passes (no migration).
- Live: on a freshly reset dev stack (`.\docker\down.ps1 -Volumes`, `.\docker\up.ps1`), `docker/e2e-smoke.ps1` passes, and every id in `Sheets`, `SourceFiles`, `Acls` and `OutboxMessages` is version 7 (its 13th hex digit is `7`; one `SELECT` per table that counts the rows that aren't returns 0).
- `docs/ARCHITECTURE.md`: the `Identity` row (line ~113) says UUIDv7 from `IIdGenerator` as current, not "Changing".
- Definition of done in AGENTS.md passes.

**Files:** `src/Scrinium.Core/Interfaces/IIdGenerator.cs` (new), `src/Scrinium.Core/ValueObjects/Identity.cs`, `src/Scrinium.Core/Models/OutboxMessage.cs`, `src/Scrinium.Infrastructure/Ids/UuidV7IdGenerator.cs` (new), `src/Scrinium.Infrastructure/Services/DocumentIngestionService.cs`, `SheetHierarchyService.cs`, `src/Scrinium.Infrastructure/Persistence/Repositories/OutboxRepository.cs`, `AclRepository.cs`, the three `Program.cs`, `docs/ARCHITECTURE.md`; tests: `tests/Scrinium.Infrastructure.Tests/UuidV7IdGeneratorTests.cs` (new; copy the style of `UploadValidatorTests.cs`), `tests/Scrinium.Ingestion.Tests/SequentialIdGenerator.cs` (new), the tests listed above, and the mechanical `Identity.New()` replacement in the 20 test files. More than the template's 5 files, but outside the new class and its tests every edit is a constructor parameter or a one-line replacement.

**Out of scope:**
- The SeaweedFS blob key (`Guid.NewGuid()` in `SeaweedFSStorageService`): STOR-1 replaces that service with S3 storage, and the S3 key should come from `IIdGenerator` there. Add that to the STOR-1 line in PLAN.md, don't change the SeaweedFS service.
- `OutboxWorkerId` and the live check's run id: diagnostics, not stored ids.
- Converting existing ids: reset the dev stack instead (see Decisions).
- Changing `DateTime` columns to `DateTimeOffset`, or `Sheet.UploadedAt`'s type.
- The `Bundles` table (ARCH-2); it will use `IIdGenerator` from the start.

## Open questions for the review

1. **Tests and `Identity.New()`.** The spec removes it and rewrites 176 test calls to `Identity.FromGuid(Guid.NewGuid())`. The alternative is to keep `Identity.New()` for tests only, which is less churn but leaves a trap for production code. Recommendation: remove it.
2. **Outbox `CreatedAt` in ingestion:** the upload's instant (recommended: one time for the whole upload) or a fresh `TimeProvider` read at each message.
