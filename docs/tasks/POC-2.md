# POC-2: Processing screen (uploads, stages, failures, retry, index and session status)

**PLAN item:** Roadmap §0, milestone POC-2: API-2, UI-20, UI-29, UI-27 (one spec for the milestone). **Status:** ready. The user answered every question in **Decisions already made** on 2026-12-22 (all the recommended options) and asked to build the whole milestone in one session without a separate spec review; anything settled during the build is listed in **Decided during build** for review afterwards.

**Goal:** A Processing screen, opened from the rail, lists the uploads the user may see with each one's stages, progress and failure reason, lets the uploader retry a failed upload, and shows the selected upload's timeline. It replaces the uploads side pane. The status bar says whether the search index has caught up and when the session ends if idle.

**How to build it:** three slices, in this order. Each passes the Definition of done on its own:

1. **API-2**: job events, progress, failed jobs keep their bundle, retry, the uploads list, index status (API, persistence, processing worker; container tests).
2. **UI-29**: index status and session timer in the status bar.
3. **UI-20 and UI-27**: the Processing screen in the client and desktop app, the rail's Processing enabled, the uploads pane removed, the results column measured.

## What exists (read before writing code)

- **Target:** `design/ui-revamp/06-processing-light.png`; XAML to copy: `design/Scrinium.Desktop.Concept/Views/ProcessingWindow.axaml` and `StatusBar.axaml`.
- **Jobs:** `IngestionJob` (stage, attempts, `LastError` for admins, `RejectionReason` for the uploader, `UploadedBy` subject, `CreatedAt`, `UpdatedAt`), `IngestionStages` (Convert → Split → Extract → Ocr → Attach → Done), `IngestionJobRepository` (every change guarded by `LockedBy = worker`), `IngestionPipeline` (retry with backoff, `FailAsync`, which marks the file and its conversion `Failed` and **deletes the new bundle left empty**). `UploadStatus.From` decides who may see a job (bundle access, or the uploader when the bundle is gone).
- **API:** `POST /api/documents/upload`, `GET /api/documents/uploads/{jobId}` (`DocumentEndpoints`). Uploaders are subjects; the API says "you" or "someone else" (`PersonRelation`), never another person's subject.
- **Outbox:** the search indexer's deliveries (`OutboxSubscriptions.SearchIndexer`) are pending while `ProcessedAt` is null; with `Attempts >= OutboxDispatcher.MaxAttempts` they are dead (`outbox_dead_letters`). Index `(Consumer, CreatedAt) WHERE ProcessedAt IS NULL`. Attach writes its sheet events with the upload's instant (`job.UploadedAt`), earlier than the job's finish.
- **Client:** `UploadViewModel` sends files one after another and polls each job; `UploadsPaneView` lists them (300 px on the right of `MainWindow`). `NavRail` shows Processing as a planned part (`PlannedFeatures.Processing`, UI-20); `StatusBar` shows `IndexStatus` and `SessionTimer` as planned parts (UI-29). `AuthenticationService` renews the access token on demand; `OidcTokenClient` reads Keycloak's token answer.

## Decisions already made (don't revisit)

1. **Failed jobs keep their bundle; Retry restarts.** A failed job no longer deletes its empty bundle, so the document number and the access chosen at upload stay. An empty bundle is invisible (no sheets). Retry puts the job back to its first stage with no attempts and sets its file (and its conversion) back to `Pending`. The glossary's rule becomes "a bundle left without sheets is deleted, unless an upload into it is still being processed **or failed and can be retried**".
2. **Who sees and who retries (until SEC-1):** the list shows the uploads whose bundle the caller may see (the same rule as the status endpoint) and the caller's own whose bundle is gone. **Only the uploader may retry**; admins get it with SEC-1. The "Mine" tab filters to the caller's own.
3. **The rail switches areas.** Processing replaces the dock area with the full screen; the dock stays in the visual tree, hidden, so open pages don't reload. The uploads side pane goes away; dropping files anywhere in the window keeps uploading.
4. **Session timer:** counts down to the refresh token's expiry (`refresh_expires_in`, which includes Keycloak's maximum session), moving forward with each renewal: "Session ends in 1 h 52 min if idle".
5. **Stage chips:** Received · Convert (only for files that need conversion) · Split · Text · OCR · Attach · Indexed. Indexed comes from the search indexer's backlog: an upload is indexed once it is done and no pending (not dead) search delivery was created at or before its finish. One cheap query, cached, shared with UI-29 and later ADMIN-1.
6. **Progress and timeline:** a new `IngestionJobEvents` table records each upload's receipt, each stage's finish, each retry, a failure and a restart, with the time and a short detail ("38 pages"). The job gets `ProgressDone` / `ProgressTotal`, updated after every OCR page. No time-left estimate.
7. **UI-27:** a live check measures the results column at 1100 px wide with the filter panel and preview open. At least 480 px closes UI-27 with no more layout change; otherwise the preview collapses below that width.
8. Planned parts stay disabled with their PLAN item; no fake data (UI-28). Scrinium stays general-purpose.

## Slice 1: API-2

1. **Core model** (`Scrinium.Core`):
   - `IngestionJobEventKind`: `Received`, `StageFinished`, `RetryScheduled`, `Failed`, `Restarted`.
   - `IngestionJobEvent` (sealed class): `Id`, `JobId`, `At` (UTC), `Kind`, `Stage` (the stage it concerns; `null` for Received and Restarted), `Detail` (≤ 200 characters, shown to people who may see the upload; never an exception message).
   - `IngestionJob`: `ProgressDone`, `ProgressTotal` (`int?`), cleared when the stage changes; `Restart(...)` is done by the repository (see 2).
   - `SourceFile.Reopen()`: `Failed` → `Pending` (throws otherwise).
   - `IngestionStages.Restart(bool ownsSourceFile, string contentType, bool hasConversion)`: an owner starts at Convert when the file needs conversion and has none yet, else Split; a non-owner at Attach.
2. **Repository** (`IIngestionJobRepository`; copy `IngestionJobRepository`'s guarded updates):
   - `AddAsync` also writes a `Received` event.
   - `AdvanceAsync(jobId, worker, finishedStage, detail, lease, ct)` moves to `Next(finishedStage)`, clears progress and writes `StageFinished`. Every stage passes its detail (Convert: "Converted to PDF"; Split: "38 pages"; Extract: "Text layer on 12 of 38 pages" or "No text layer" for PDFs, "Metadata read" otherwise; Ocr: "Read 26 pages by OCR" or "No pages needed OCR"; Attach: "38 sheets in document 10452").
   - `RenewLeaseAsync(jobId, worker, lease, ct)` replaces Ocr's same-stage advance (batch commits).
   - `ReportProgressAsync(jobId, worker, done, total, ct)` (guarded; no event).
   - `RetryLaterAsync` writes `RetryScheduled` ("Attempt 2 of 5 failed; trying again"), `FailAsync` writes `Failed` (the rejection reason, or `UploadStatus.GenericError`).
   - `RestartAsync(jobId, ownsSourceFile, stage, ct)`: only when `Stage = Failed`; resets attempts, errors, rejection reason, progress, lease and `NotBefore`; writes `Restarted`. Returns `false` when the job isn't failed.
   - `ListAsync(UploadListQuery, ct)` and `CountAsync(...)`: visible jobs (an ACL row of the bundle holds one of the caller's tokens, or the bundle is gone and the caller uploaded it), filter `All | InProgress | Failed | Mine`, newest first, keyset paging on (`CreatedAt`, `Id`), page size ≤ 100 (default 50); each item joined with its source file (name, content type, size, page count, whether it was converted) and its bundle's document number. `GetEventsAsync(jobId, ct)`.
   - EF: `IngestionJobEvents` table, index on (`JobId`, `At`); index on `IngestionJobs (UploadedBy, CreatedAt)` and `(CreatedAt, Id)`. One migration.
3. **Pipeline:** `FailAsync` keeps the bundle (remove `DeleteBundleLeftEmptyAsync`); Ocr reports progress after each page. Tests that expected the bundle to be deleted change to expect it kept (a design change approved by the user, not a weakened assertion).
4. **Retry** (`UploadRetryService` in Infrastructure, one transaction): the caller must be the uploader (else 404 if they can't see the job, 403 if they can); the job must be `Failed` (409 otherwise); its bundle must exist (409 "The document this upload was added to no longer exists."). The file is reopened with a guarded update (`WHERE Status = 'Failed'`): the job that reopens it owns it; if the file is `Pending` or `Ready` (another retry got there first, or it never failed), the job becomes a non-owner and starts at Attach, which waits for the file. A conversion that failed is reopened with its original.
5. **Index status** (`IIndexStatusService`, Infrastructure): `PendingChanges` (pending, not dead, search deliveries), `FailedChanges` (dead), `OldestPendingAt`; cached 5 s with `TimeProvider`. `IndexStatus.IsIndexed(finishedAt)` is the pure rule from decision 5.
6. **Endpoints** (`UploadEndpoints`, copy `DocumentEndpoints`):
   - `GET /api/uploads?filter=all|in_progress|failed|mine&after=<cursor>&limit=50` → `{ items, nextCursor, counts: { all, inProgress, failed, mine } }`. Item: `jobId`, `bundleId`, `documentNumber`, `fileName`, `contentType`, `sizeBytes`, `pageCount`, `converted`, `uploadedAt`, `uploadedBy` (`you` / `someone_else`), `state` (`processing | ready | failed`), `stage` (the current or failed stage), `stages` (the chips, each `name` and `state`: `done | active | failed | pending | skipped`), `progress` (`{ done, total }` or null), `error` (as the status endpoint gives it), `indexed`, `canRetry`.
   - `GET /api/uploads/{jobId}` → the item plus `events` (`at`, `kind`, `stage`, `detail`); 404 like the status endpoint.
   - `POST /api/uploads/{jobId}/retry` → 202 with the item; 403/404/409 as above.
   - `GET /api/status/index` → `{ pendingChanges, failedChanges, upToDate }`, any signed-in user.
   - Pure mapping in Core (`UploadStageChips.For(job, file, indexed)`), tested without mocks.

**Done when (slice 1):** each endpoint and rule above has a test (API tests with `ScriniumApiFactory`, repository tests on SQLite, pure tests in Core); container tests cover the visible-jobs query, keyset paging and the reopen race on PostgreSQL, the migration, and the index status query; the Definition of done passes, container tests included.

## Slice 2: UI-29

- `IScriniumApiClient.GetIndexStatusAsync`; the client polls it every 15 s while signed in and the API is reachable (and once after each upload finishes). Status bar: "Search index up to date", "Indexing 12 changes" (accent icon), or "12 changes could not be indexed" (error brush; admins repair them in ADMIN-1). Hidden while signed out or unreachable.
- `TokenSession` gains `RefreshExpiresAt` (from `refresh_expires_in`; `null` when Keycloak sends none); `AuthenticationService` exposes `SessionEndsAt` and a change event. The status bar shows "Session ends in 1 h 52 min if idle" (minutes, refreshed every 30 s by `TimeProvider`), "Session ends in under a minute if idle", hidden without a value. `SessionTimeFormat` is pure and tested.
- Remove `IndexStatus` and `SessionTimer` from `PlannedFeatures` and enable the panels.
- **Done when:** view model tests cover every text and the polling; `MainWindowTests` cover the status bar; a live check `status-bar` passes against the stack with its screenshot looked at.

## Slice 3: UI-20 and UI-27

- **Client** (`ProcessingViewModel`, `UploadRowViewModel`, `UploadTimelineViewModel` in `Scrinium.Client/ViewModels/`): tabs All / In progress / Failed / Mine with counts, rows (type badge, file name, size, "You" or "Someone else", stage chips, status text, Retry for `canRetry`), load more at the end of the list, the selected upload's timeline (header with size, pages, uploader and time; the current stage and an OCR progress bar "OCR page 15 of 38"; the events; Open document when ready; Retry when failed). Refreshes every 2 s while the screen is shown and an upload is in progress, every 15 s otherwise, and at once when a local upload is accepted; stops while hidden or signed out. Files still being sent (no job yet) show at the top as "Uploading" rows from `UploadViewModel`, and rows that the API refused show their error.
- **Shell:** `MainWindowViewModel.ActiveArea` (`Search` or `Processing`); the rail's Processing enabled with a badge of uploads in progress; the dock hidden (not removed) while Processing shows; Escape or the rail's Search goes back. The drop zone opens the file picker on click; drops anywhere still upload. "Upload a folder" and "Import sources" are planned parts (STOR-3 and IMPORT-1); the drop zone's "New uploads get" and the timeline's "Applied at upload" are planned (SEC-5). Cancel isn't shown (no PLAN item). Remove `UploadsPaneView` and its toggle; the status bar's running uploads click through to Processing.
- **UI-27:** the `processing` live check (new) and the existing `search-screen` check measure the results column at 1100 px with filters and preview open.
- Remove `PlannedFeatures.Processing`.
- **Done when:** view model tests for tabs, paging, refresh timing, retry and selection; `MainWindowTests` for the area switch, the rail badge, retry with a real click and drop on the window; the live check `processing` uploads a good file and a damaged one through the real API, sees the stages advance to Indexed, sees the failure with its reason, retries it (it fails again with the same reason) and passes, screenshots looked at; a real-window step checks that an open document's page survives switching to Processing and back (`docking-webview` gains the step, Windows only); the Definition of done passes.

## Out of scope

Cancelling uploads, admins seeing everyone's uploads and retrying them (SEC-1), upload defaults (SEC-5), folder upload and resumable uploads (STOR-3), import sources (IMPORT-1), notifications (NOTIFY-1), charts (ADMIN-1/CHART-1), deleting failed uploads and their empty bundles (new follow-up item), a time-left estimate.

## Decided during build

For review (2026-12-22):

1. **Session end from the refresh token's `exp`.** The desktop sign-in (Avalonia's OAuth response) has no `refresh_expires_in`, so `AuthenticationService` reads the refresh token's JWT `exp` (Keycloak's refresh tokens are JWTs); an opaque token shows no timer. It moves with each renewal that brings a new refresh token. The access token's expiry is never used, so the label stays right when POC-3 shortens access tokens to 5 minutes (30-minute idle timeout, 10-hour maximum; `docs/ARCHITECTURE.md` "Decided changes (access design, 2026-12-22)"): it then reads e.g. "Session ends in 28 min if idle" and moves forward on each renewal (`AuthenticationServiceTests.SessionEndsAt_ShortAccessTokenLongerRefreshToken_FollowsTheRefreshToken`). The realm's lifetimes are unchanged in POC-2.
2. **Reopening a failed file** is a guarded repository update (`ISourceFileRepository.ReopenIfFailedAsync`, `WHERE Status = Failed`) instead of a domain method, so two retries can't both take the file.
3. **A retry takes over an orphaned pending file:** a job failed without its file marked failed would otherwise restart as a non-owner and wait forever; the retry owns the file when no other unfinished job uses it.
4. **Paging cursor is (time, skip)** rather than (time, id): job ids are not comparable in EF's translation. The cursor is opaque Base64Url, at most 64 characters.
5. **`GET /api/uploads/{jobId}` returns `{upload, events}`**; the older `GET /api/documents/uploads/{jobId}` stays for the upload button's polling.
6. **Dead search deliveries don't block "Indexed"**: an upload is indexed when no live pending delivery is as old as its finish; dead letters show in the status bar as "n changes could not be indexed".
7. **Processing list refresh**: every 2 s while something is in progress, else 15 s, only while the screen shows; this app's accepted or finished uploads refresh it at once even while hidden, which keeps the rail's badge current. A refresh reloads up to 100 rows from the start; rows loaded past 100 with Load more drop off at the next refresh.
8. **Local rows**: files still being sent, or refused by the client or the API before getting a job, show above the list from `UploadViewModel`; accepted ones leave it for the API's row.
9. **A search answered while Processing shows** (typed in the top bar) switches back to the search; Escape and the rail's Search and Open do too. The status bar's "n uploading" opens Processing.
10. **UI-27 measured 362 px** (1100 px window, filters 260 + preview 400). As decided, the preview gives way below 480 px for the results, but only **while the filter panel is open**: closing the filters at 1100 px brings the preview back with 624 px for the results (`SearchView.IsPreviewCrowded`). At 1440 px both fit (704 px).
11. **Tight viewer toolbar test**: without the uploads pane a split at 1100 px leaves each pane about 510 px (not tight), so `TightToolbar_SplitPaneNarrowerThan440_ZoomMovesIntoMore` narrows the window to 900 px.
12. **Planned parts added**: Upload a folder (STOR-3), Import sources (IMPORT-1), "New uploads get" and "Applied at upload" (SEC-5). The concept's barcode timeline line (ING-8) and Cancel were left out.
13. **Damaged-file failure** in the live check is the renderer's immediate rejection ("The file is incomplete: it ends early, perhaps cut off during the upload."), so the check needs no retry backoff.