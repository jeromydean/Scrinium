# ARCH-3: Staged, asynchronous ingestion

**PLAN item:** Roadmap §1 "Architecture foundations", ARCH-3 (decision D4; review finding F1 in `docs/ARCHITECTURE_REVIEW.md`). **Status:** done 2026-12-20 (ARCH-3a, 3b, 3c in one session; see `docs/HISTORY.md`). Written and approved by the user the same day with every recommendation in "Review questions" below.

**Goal:** An upload returns `202 Accepted` within about the time it takes to send the file. Before it returns, the original blob is stored, and a new upload already has its bundle and document number. Rendering and metadata extraction run later in a separate processing worker, one short, retryable transaction per stage. The sheets appear once their stage is done. The client shows "Processing…" for an upload until its sheets exist, and "Failed" with a reason if processing gave up. The API no longer references the rendering code (`Scrinium.Ingestion`). The HTTP clients the pipeline uses get standard retries and timeouts.

**Why it is split:** the PLAN line is about 40 files. As with ARCH-1 and ARCH-2, it is one design built in three steps. Each step is its own `implement ARCH-3a` / `3b` / `3c` conversation. Each ends with the Definition of done passing and leaves the system working. PLAN.md gets three lines, ARCH-3a, ARCH-3b and ARCH-3c, that point here. 3a is the large one (about 30 files): the upload, the job table, the stages and the new host have to change together, or uploads would stop producing sheets.

## Decisions already made (don't revisit)

- **Development phase: no data migration** (AGENTS.md). After 3a, reset the dev stack with `.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`. Say so in the task's notes.
- **Stages today are the two the mocks provide.** Building the pipeline must not wait for real converters.
  - `Split`: count the pages, render and store each page's renditions, and store the page texts. This is `IDocumentSplitter`, today `MockDocumentSplitter`.
  - `Extract`: the file metadata. This is `IFileMetadataExtractor`, today `MockFileMetadataExtractor`.
  - `Attach`: create the sheets in the bundle and write their outbox events.
  
  `Convert` (CONV-1) and `Ocr` (ING-3) are added by those items, as new values of the stage enum and new stage classes. ARCH-3 only leaves room for them: the stage order lives in one place (`IngestionStages.Next`), not spread through the code.
- **The upload request** (`DocumentIngestionService.IngestDocumentAsync`, which keeps its name):
  1. Validate as today (size, type, signature, tokens, subject). For an append, check access to the bundle (unknown or forbidden is "not found", as today).
  2. Hash the content (SHA-256, as today).
  3. If an original with that hash exists, reuse it, whatever its status. Otherwise PUT the blob **before** the transaction. The PUT is the slow part, and it holds no database connection.
  4. In one short transaction:
     - For a new upload: create the `Bundle` (document number, ACL rows from the caller's tokens) and its `BundleIndexed` event, as today.
     - For a new file: create `SourceFile` with `Status = Pending` and `PageCount = null`.
     - Create the `IngestionJob`.
     
     No bundle lock is taken here: the upload adds no sheets.
  5. If the transaction fails, delete the blob it PUT (as today).
  6. Return `IngestionAccepted(JobId, BundleId, DocumentNumber)`.
  
  The 50 MB limit and the buffering of non-seekable streams stay (STOR-3 changes them).
- **`SourceFile` gains `Status`** (`SourceFileStatus`: `Pending`, `Ready`, `Failed`; stored as a string, max 20).
  - `CreateOriginal` makes a `Pending` file with no page count.
  - `MarkSplit(int pageCount)` sets the page count.
  - `MarkReady()` and `MarkFailed()` set the end states.
  - `CreateConversion` (no caller until CONV-1) makes a `Ready` file.
  
  `PageCount = null` keeps its meaning, "no fixed pages", only for `Ready` originals. While a file is `Pending`, its page count is not known yet. `FindOriginalByContentHashAsync` returns files in any status. The race of two identical uploads at the same moment storing two source files exists today too, and stays (harmless: two copies).
- **`IngestionJob`** (Core model, new `IngestionJobs` table). One job is one upload.
  - Identity and inputs:
    - `Id` (UUIDv7)
    - `SourceFileId` (FK, `Restrict`)
    - `BundleId`
    - `OwnsSourceFile` (`true` when this upload stored the file, so this job processes it)
    - `UploadedAt` and `UploadedBy` (the upload facts the sheets get, as today: one timestamp per upload)
  - Progress:
    - `Stage` (`IngestionStage`: `Split`, `Extract`, `Attach`, `Done`, `Failed`; string, max 20)
    - `Attempts` (attempts at the current stage)
    - `NotBefore` (when it may be claimed again)
    - `LockedUntil`, `LockedBy`
    - `LastError` (max 2000, as the outbox)
  - `CreatedAt`, `UpdatedAt`.
  
  Indexes:
  - partial index on (`NotBefore`) `WHERE "Stage" NOT IN ('Done','Failed')` for claiming
  - index on `SourceFileId`, for "is another job processing this file"
  
  `BundleId` has **no** foreign key (question 3): a job outlives a bundle that was deleted while it was waiting, and fails with a clear error instead of blocking the delete.
  
  A job that doesn't own its file starts at `Attach`. That stage waits until the file is `Ready`: see "Waiting" below.
- **Claiming copies the outbox pattern** (ARCH-1). `IIngestionJobRepository.ClaimAsync(worker, lease, ct)` claims **one** job, because processing is CPU-heavy and runs one job at a time per slot. It runs one statement, a raw string literal with parameters:

  `UPDATE "IngestionJobs" SET "LockedUntil" = @until, "LockedBy" = @worker WHERE "Id" = (SELECT "Id" FROM "IngestionJobs" WHERE "Stage" NOT IN ('Done','Failed') AND "NotBefore" <= @now AND ("LockedUntil" IS NULL OR "LockedUntil" < @now) ORDER BY "NotBefore", "CreatedAt" LIMIT 1 FOR UPDATE SKIP LOCKED) RETURNING …`
  
  - The lease is 10 minutes by default (`Processing:LeaseDuration`), far longer than one mock stage. Every stage that completes renews it, because advancing the stage is itself an update `WHERE "LockedBy" = @worker`.
  - Concurrency: `Processing:Concurrency` (default 1) jobs at a time per process. Scaling out means more processes.
  - SQLite (unit tests) uses a plain select-then-update without the lock, as the outbox repository does.
- **Each stage is one short transaction, and is safe to run twice.**
  - `Split`:
    - Read the original blob into a temp stream. Split it, and PUT each page's three renditions with keys from `RenditionKeys.For` (deterministic, so a retry overwrites).
    - Then, in one transaction: `MarkSplit(pageCount)`, the `PageTexts` rows (replacing any from an earlier attempt), and the job advanced to `Extract`.
    - Zero pages is a permanent failure (see "Failures").
  - `Extract`: run the extractor and `FileMetadataPolicy.Apply` as today. In one transaction: replace the file's metadata rows, `MarkReady()`, and advance the job to `Attach`. An extractor error still logs a warning and stores no metadata, as today; it does not fail the job.
  - `Attach`, in one transaction:
    1. Lock the bundle (`IBundleRepository.LockAsync`, ARCH-2 rule).
    2. Read the next position.
    3. Add one sheet per page with **one** `SaveChangesAsync`: new `ISheetRepository.AddRangeAsync`. A 300-page file is one round trip, not 300.
    4. Write one `SheetIndexed` per sheet, also in one round trip: `IOutboxRepository.AddRangeAsync`.
    5. Touch the bundle.
    6. Set the job to `Done`.
    
    The outbox events carry `UploadedAt`, as today.
  - A stage whose job lost its lease (the advance updates 0 rows) rolls back. The other worker that took the job does the stage again.
- **Waiting.** A job at `Attach` whose source file is still `Pending` (another job owns it) doesn't run. It moves `NotBefore` 5 seconds ahead without counting an attempt, and stays at `Attach`. If the file is `Failed`, the job fails with "The file could not be processed".
- **Failures.**
  - Transient errors are anything except cancellation and `IngestionRejectedException`. They increment `Attempts`, store `LastError`, release the lease and set `NotBefore = now + min(10 s × 2^(attempts−1), 5 min)`. After 5 attempts at one stage (`Processing:MaxAttempts`), the job is `Failed`.
  - `IngestionRejectedException` is a new Core exception for "this file can't be processed", such as no pages or a corrupt or password-protected file. It fails the job at once.
  - When a job that owns its file fails, the file becomes `Failed` too, and so do the jobs waiting on it, the next time they are claimed.
  - A failed job logs an `Error` with the job, file, stage and error (`[LoggerMessage]`).
  - The blob and any renditions of a failed file stay. Cleaning them up is STOR-4 and RET-1.
- **A new bundle whose only upload failed is deleted** (question 4). In the transaction that fails the job:
  - If the bundle has no sheets and no other unfinished job, delete it. Its ACL rows go by cascade and its number is retired. Write a `BundleIndexed` event so its bundle document is removed.
  - The job keeps the `BundleId` (there is no FK), so the client can still show what failed.
- **Moves don't delete a bundle that is waiting for an upload.** `SheetHierarchyService.MoveToBundleAsync` keeps a source bundle that ends up empty if it has an unfinished job: new `IIngestionJobRepository.HasUnfinishedForBundleAsync`. The job's `Attach` fills it later. The rule "a bundle has at least one sheet" becomes: "…, except while its uploads are still being processed".
- **Upload status endpoint.** `GET /api/documents/uploads/{jobId}` returns `UploadStatusResponse`:
  - `JobId`, `BundleId`, `DocumentNumber` (null if the bundle is gone)
  - `State`: `Processing` (any stage before `Done`), `Ready` or `Failed`
  - `Error`: a short message for `Failed`, never a stack trace. The stage's exception message is used only for `IngestionRejectedException`; anything else shows "Processing failed".
  
  Access: the caller must have access to the job's bundle. A job whose bundle is gone is readable only by its uploader (`UploadedBy` = the caller's subject). Unknown or forbidden is `404`. The lookup is pure logic in `UploadStatus.From(job, bundle, callerTokens, subject)`, tested directly.
- **`POST /api/documents/upload` returns `202 Accepted`** with a `Location` header pointing at the status endpoint and the body `{ jobId, bundleId, documentNumber }`. Errors are unchanged: 400, 403, 404.
- **The processing worker is its own deployable:** a new project `src/Scrinium.Processing` (Worker SDK, like `Scrinium.Worker`), with no tests project of its own. Its logic lives in Infrastructure, where the other services are tested: `Services/Processing/IngestionPipeline.cs` and one class per stage. Its tests go in `tests/Scrinium.Ingestion.Tests`, over SQLite like `DocumentIngestionIntegrationTests`.
  - The host `Program.cs` registers the DbContext, the repositories, storage, `IDocumentSplitter` and `IFileMetadataExtractor` (the mocks, moved from the API), the pipeline, and a `ProcessingWorker : BackgroundService`.
  - Each loop: claim, run one stage, and repeat while there is work. Otherwise wait for a signal or 5 s (`Processing:PollInterval`).
  - It runs the job's stages back to back while it holds the lease, so a job normally completes in one claim. Stopping between stages is safe.
  - The API drops its reference to `Scrinium.Ingestion` and its splitter and extractor registrations.
- **Wake-ups reuse `LISTEN/NOTIFY`.**
  - `PostgresOutboxSignal` takes its channel name as a constructor argument (`scrinium_outbox` for the Worker, `scrinium_ingestion` for processing). It is renamed only if the user agrees (question 6).
  - The migration adds an `AFTER INSERT OR UPDATE OF "NotBefore"` trigger on `IngestionJobs`, `FOR EACH STATEMENT`, that calls `pg_notify('scrinium_ingestion', '')`.
- **Queue depth for autoscaling is a view**, as dead letters are for the outbox. The migration creates `ingestion_queue`: per stage, the count of unfinished jobs and the age of the oldest. KEDA's PostgreSQL scaler, or any autoscaler that can run a query, reads it. Metrics come with OPS-3.
- **Indexing is unchanged.** The `Attach` stage writes the same `SheetIndexed` events that the upload writes today. `BundleIndexed` is still written at bundle creation, in the upload request. A new bundle's document is in Solr before it has sheets. That is harmless: hits are sheet documents only.
- **Resilience (3c).** `Microsoft.Extensions.Http.Resilience` (approved): `AddStandardResilienceHandler()` on every typed `HttpClient` the API, Worker and processing worker register.
  - The clients today are SeaweedFS (`SeaweedFSStorageService`), Solr search (`SolrSearchService`) and the Solr schema (`SolrSchemaInitializer`). Tika, Gotenberg and S3 get it in their own items (ING-5, CONV-1, STOR-1), which the PLAN lines will say.
  - Options come from configuration sections (`Http:Resilience:Storage`, `Http:Resilience:Search`), with these defaults:
    - total timeout 30 s for Solr and 120 s for blob PUTs and GETs (a 50 MB file)
    - attempt timeout 10 s for Solr and 60 s for blobs
    - 3 retries with exponential backoff and jitter
    - the standard circuit breaker
  - Retries apply to idempotent requests only: GET, PUT and DELETE, plus Solr's `select` POST, which is a read, and its `update` POST, which is idempotent because the documents carry their ids. `SeaweedFSStorageService.UploadBlobAsync` POSTs to a new file id (`/dir/assign` then a write), so it must not be retried blindly. Its requests opt out of the retry with `HttpRequestMessage` resilience context properties, and only its timeout applies (question 7).
  - The current `HttpClient.Timeout` values are raised above the handler's total timeout, so the handler decides.

## Steps

### ARCH-3a: Jobs, stages, the processing worker and `202`

**Done when:**
- New:
  - `SourceFileStatus` and `SourceFile.Status`, `MarkSplit`, `MarkReady`, `MarkFailed`
  - `IngestionJob`, `IngestionStage`, `IngestionStages.Next` and `IngestionRejectedException`
  - `IIngestionJobRepository` (`AddAsync`, `GetByIdAsync`, `ClaimAsync`, `AdvanceAsync`, `DeferAsync`, `FailAttemptAsync`, `HasUnfinishedForBundleAsync`, `HasUnfinishedForSourceFileAsync`) and `IngestionJobRepository`
  - `ISheetRepository.AddRangeAsync` and `IOutboxRepository.AddRangeAsync`
  
  The EF mapping and the migration `IngestionJobs` (table, indexes, trigger, `ingestion_queue` view) are generated.
- The upload stores the blob, the bundle (when new), the pending source file and the job, and returns `IngestionAccepted`. The endpoint returns `202` with `Location`. `GET /api/documents/uploads/{jobId}` works as described.
- `IngestionPipeline` runs the stages, retries, waits on another job's file, fails jobs, and deletes the empty new bundle of a failed upload, as described. `SheetHierarchyService` keeps a waiting empty bundle.
- `src/Scrinium.Processing` exists, is in `Scrinium.slnx` and runs the pipeline. The API no longer references `Scrinium.Ingestion`.
- `docker/README.md`, `docker/e2e-smoke.ps1` and `docker/ui-live-check.ps1` (and `AGENTS.md` "UI live check") start and expect the processing worker as well. `e2e-smoke.ps1` expects `202`, then waits for the status endpoint to say `Ready`.
- `INGESTION.md` (§1, §3, §4, §8: the upload transaction and the stages; the "Changing" note loses ARCH-3) and `docs/ARCHITECTURE.md` (request flow, glossary: ingestion job and stage; the D4 row becomes a current decision) describe the pipeline.
- Tests:
  - Core:
    - `SourceFileTests`: a new original is `Pending` with no page count; `MarkSplit` sets the count; `MarkReady` and `MarkFailed`; a conversion is `Ready`.
    - `IngestionJobTests`: an owner starts at `Split` and a non-owner at `Attach`; inputs are validated.
    - `IngestionStagesTests`: `Split` → `Extract` → `Attach` → `Done`; `Next` of `Done` or `Failed` throws.
    - `UploadStatusTests`: processing, ready and failed states; access through the bundle; the uploader can see a job whose bundle is gone; a stranger gets nothing; a transient error's text is hidden.
  - `IngestionJobRepositoryTests` (SQLite):
    - claim skips done, failed, locked and not-yet-due jobs
    - claim takes the oldest due job
    - advance and fail are dropped when the lease belongs to another worker
    - the backoff and attempt counts
    - `HasUnfinished…`
  - `DocumentIngestionIntegrationTests` (reworked):
    - a new upload creates the bundle with ACL rows, `BundleIndexed`, a pending file and an owning job at `Split`, and no sheets
    - an identical upload reuses the file, and its job doesn't own it
    - an append to a forbidden or unknown bundle is "not found" and stores nothing
    - a failing transaction deletes the PUT blob
  - `IngestionPipelineTests` (SQLite, mock splitter and extractor, a fake `IStorageService`, `FakeTimeProvider`):
    - a job runs through `Done`: page texts, metadata, the file `Ready`, sheets at 1024, 2048, …, one `SheetIndexed` per sheet with the upload's time
    - an append continues after the bundle's last position
    - running `Split` twice leaves one set of page texts
    - a transient splitter error retries with backoff, and fails after 5 attempts with the error logged
    - zero pages fails at once
    - a non-owning job waits while the file is `Pending`, attaches once it is `Ready`, and fails when it is `Failed`
    - a failed new upload deletes its empty bundle and writes `BundleIndexed`, but a failed append leaves the bundle alone
    - a deleted target bundle fails the job
    - an extractor error still completes the job without metadata
  - `SheetHierarchyServiceTests`: a move that empties a bundle with an unfinished job keeps the bundle.
  - API `DocumentEndpointTests`: `202` with `Location` and the body; the status endpoint returns 200 and 404.
  - The client is not changed in 3a: it reads `bundleId` from the `202` body as it reads it from the `200` body today. A `ScriniumApiClientTests` case shows that a `202` with the new body still returns the bundle id.
  - Container tests:
    - `IngestionJobClaimTests`: two concurrent claimers on real PostgreSQL never get the same job; a job with an expired lease is claimed again; the `NOTIFY` trigger fires on insert; the `ingestion_queue` view counts per stage.
    - `DocumentIngestionTests` adapted to run the pipeline after the upload.
  - `e2e-smoke.ps1` and the UI live check pass against the dev stack with the API, Worker and processing worker running. Look at the live check's screenshots.

### ARCH-3b: "Processing" state in the client

**Done when:**
- `IScriniumApiClient.UploadAsync` returns `UploadAccepted(Guid JobId, Guid BundleId, long DocumentNumber)`, and the new `GetUploadStatusAsync(jobId)` returns `UploadStatus(State, Error)`.
- `UploadState` gains `Processing`. `UploadViewModel` moves an item to `Processing` after the `202` and polls the status: every 1 s for the first 10 s, then every 5 s, through `TimeProvider`. The item becomes `Done` on `Ready`, or `Failed` with the server's error. Polling stops when the window closes or the user signs out (the view model's cancellation). A transient error while polling keeps polling; `404` fails the item with "The upload is no longer available". `UploadItem.Describe` gives "Processing…", and `IsActive` includes `Processing`.
- The desktop upload list shows the new state (existing styles; no new controls).
- The UI live check gets `UploadProcessingCheck`, registered in `Program.Checks`: an upload goes through "Processing…" to "Done" in the upload list, then a search finds it. `LiveUpload.CreateAsync` waits for `Ready` before it reads the bundle.
- Tests:
  - `ScriniumApiClientTests`: parses the `202` body; status `Processing`, `Ready` and `Failed`; `404`.
  - `UploadViewModelTests` (`FakeTimeProvider`): `Processing` then `Done`; `Processing` then `Failed` with the message; the poll interval steps from 1 s to 5 s; a transient error keeps polling; cancellation stops polling.
  - `UploadItemTests`: "Processing…" and `IsActive`.
  - Desktop headless `MainWindowTests`: the upload list shows "Processing…".
  - The UI live check passes, including the new check. Look at its screenshots.

### ARCH-3c: Standard retries and timeouts on HTTP clients

**Done when:**
- `Microsoft.Extensions.Http.Resilience` (pinned, notices in `third-party/`) is added to the Infrastructure project. A registration helper, `HttpResilience.AddScriniumResilience(this IHttpClientBuilder, IConfiguration, string section)`, sets the defaults above, and the API, Worker and processing worker use it for every typed client.
- `SeaweedFSStorageService.UploadBlobAsync` is excluded from retries as described.
- `ARCHITECTURE.md` gets a row for "Standard resilience on internal HTTP clients", and the CONV-1, ING-5 and STOR-1 PLAN lines say "use `AddScriniumResilience`".
- Tests:
  - `HttpResilienceTests` (fake `RecordingHttpMessageHandler`, no network, `FakeTimeProvider` where the pipeline allows it): a GET that fails with 503 twice then succeeds is sent 3 times; a 400 is not retried; the upload POST is sent once on a 503; an attempt that hangs is cut off at the attempt timeout.
  - The existing `SolrSearchServiceTests` and `SeaweedFsStorageServiceTests` still pass.
  - Container tests pass, since the change touches Solr and blob storage clients.

**Files (all steps):**
- Core: `Models/` (`SourceFile`, `SourceFileStatus`, `IngestionJob`, `IngestionStage`, `IngestionAccepted`), `Ingestion/` (`IngestionStages`, `IngestionRejectedException`, `UploadStatus`), `Interfaces/` (`IIngestionJobRepository`, `IDocumentIngestionService`, `ISheetRepository`, `IOutboxRepository`).
- Infrastructure: `Persistence/` (context, migration, `IngestionJobRepository`, `SheetRepository`, `OutboxRepository`), `Services/` (`DocumentIngestionService`, `SheetHierarchyService`, `Processing/`), `Outbox/PostgresOutboxSignal.cs`, `Http/HttpResilience.cs`.
- New `src/Scrinium.Processing/` (`Program.cs`, `ProcessingWorker.cs`, `ProcessingOptions.cs`, `appsettings*.json` without secrets) and `Scrinium.slnx`.
- API: `Program.cs`, `Endpoints/DocumentEndpoints.cs`, `UploadStatusResponse.cs`, and its `.csproj` (drop `Scrinium.Ingestion`).
- Worker: `Program.cs`.
- Client: `IScriniumApiClient`, `ScriniumApiClient`, `Api/UploadAccepted.cs`, `Api/UploadStatus.cs`, `Uploads/UploadState.cs`, `ViewModels/UploadViewModel.cs`, `UploadItem.cs`.
- Desktop: the upload list in `MainWindow.axaml` if it needs the state. `Scrinium.Desktop.LiveCheck` (`LiveUpload.cs`, `Checks/UploadProcessingCheck.cs`, `Program.cs`).
- Scripts: `docker/e2e-smoke.ps1`, `docker/ui-live-check.ps1`, `docker/README.md`.
- Docs: `INGESTION.md`, `docs/ARCHITECTURE.md`, `AGENTS.md` (UI live check paragraph), `PLAN.md`.
- The matching test projects.
- Copy:
  - repository → `OutboxRepository.cs` (claim SQL and lease checks)
  - claim container test → `OutboxClaimTests.cs`
  - host → `src/Scrinium.Worker/Program.cs` and `Worker.cs`
  - multi-step workflow test → `DocumentIngestionIntegrationTests.cs`
  - client view model test → `MainWindowViewModelTests.cs`
  - live check → `Checks/ThumbnailStripCheck.cs`

**Out of scope:**
- Real converters, renderers, extractors and OCR, and their stages: CONV-1, ING-1, ING-5, ING-3. Rendering out of process for hostile PDFs comes with ING-1. The processing worker is already its own process, but it is not sandboxed.
- Retrying or cancelling failed jobs (an admin command), and a user "delete this failed upload" (RET-1).
- Cleaning up blobs and renditions of failed files (STOR-4).
- Resumable or larger uploads, and streaming the upload straight to storage (STOR-3).
- Lease renewal (a heartbeat) during one long stage. Mock stages take milliseconds; OCR (ING-3) will need it.
- Metrics and health endpoints for the processing worker (OPS-3).
- A container image or compose service for the API, Worker or processing worker (OPS-1 or a deployment item).
- Push notifications to the client (SignalR). The client polls.
- No packages beyond `Microsoft.Extensions.Http.Resilience` and the existing `Microsoft.Extensions.Hosting` for the new host (question 1).

## Review questions

Each has a recommendation; say which you accept or change.

1. **Package for the new host.** `src/Scrinium.Processing` needs `Microsoft.Extensions.Hosting` (10.*) and `Microsoft.Extensions.Http` (10.*), which the Worker already uses. `Microsoft.Extensions.Http` is pre-approved, but `Microsoft.Extensions.Hosting` is not on the list. **Recommendation:** approve it for the processing worker (same version as the Worker).
2. **A job table, or the outbox?** The outbox already has leases, attempts and dead letters, so processing could be one more consumer (`processing`) of an `UploadAccepted` event. **Recommendation:** a separate `IngestionJobs` table.
   - A job has a stage, a per-stage backoff, a 10-minute lease (the outbox has one 2-minute lease for every consumer) and a status that clients read.
   - The outbox's events are immutable facts that are deleted after 7 days.
   - The claim SQL is copied, so the extra code is small.
3. **No foreign key from `IngestionJobs.BundleId` to `Bundles`.** **Recommendation:** no FK, as above. With `Restrict`, a failed new upload couldn't delete its empty bundle without deleting its own job too. With `Cascade`, the client's status lookup would get 404 instead of "Failed".
4. **What happens to a new bundle whose only upload failed?** **Recommendation:** delete it (number retired, bundle document removed). Keeping it would leave a numbered, empty, invisible bundle until RET-1. The job still shows the failure.
5. **A `Status` on `Bundle`?** ARCH-2 left bundle status to ARCH-3. **Recommendation:** no column. Status lives on the upload (job). A bundle is either visible with its sheets, or has none yet. "This bundle has an upload in progress" can be derived from `IngestionJobs` if a later item needs it.
6. **Rename `PostgresOutboxSignal`** to `PostgresNotifySignal`, now that it serves two channels? **Recommendation:** yes. It is one file (AGENTS.md asks before renaming).
7. **Retries on the blob upload POST.** SeaweedFS's assign-then-write makes a blind retry write a second blob. **Recommendation:** no retry for `UploadBlobAsync`, only the timeout. If a retry is wanted, retry the whole assign-then-write inside the service, which would leave an orphan blob on a partial failure (STOR-4 cleans those).
8. **Split into 3a, 3b and 3c** as above? **Recommendation:** yes. The client keeps working after 3a: a `202` is a success, and the body still has `bundleId`. 3b only adds the processing state.