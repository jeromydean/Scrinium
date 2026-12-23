# POC-4: System health (admin area)

**PLAN item:** Roadmap §0, milestone POC-4: ADMIN-1, CHART-1 (one spec for the milestone). **Status:** draft, waiting for the user's review. Written 2026-12-22 while POC-3 was being built; the user answered the open questions (**Decided at review**). Choices this spec makes on its own are in **Choices to review**. Anything settled during the build goes in **Decided during build**.

**Goal:** An admin opens Admin → System status and sees at once what is wrong in the deployment, in plain words, with a button to the fix. They can check that every service and process answers and runs the same version, follow the search index, the outbox and the processing queue, find failures grouped by cause, and rebuild the search index or change its replicas while search keeps working. Every admin action is an outbox event with AUDIT-0's who, when and from where.

**Why (the user, 2026-12-22):** admins of other systems find it hard to spot problem areas in their deployments. The page leads with **problems** (what is wrong, why it matters, what to do), not with raw numbers. The numbers and charts are there to explain a problem.

**Needs:** POC-3 done (permissions, `ICurrentPrincipal`, AUDIT-0's actor on outbox events). If POC-3 changed a name this spec uses, follow POC-3's code and note it in **Decided during build**.

**How to build it:** five slices, in this order. Each passes the Definition of done on its own. Slice 2 puts the index behind an alias, so reset the dev stack after it (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`) and say so in the task notes.

1. **Health foundation:** permissions, dependency checks, heartbeats from every process, probe endpoints, the health API.
2. **Search index behind an alias:** online rebuild, index settings, cluster view, mapping out of date.
3. **Queues, failures, capacity and problems:** outbox and dead letters with retry, the processing queue, failures by reason, disk and drift, the problems list.
4. **CHART-1 and System status:** the charts package, chart data, the Settings area, the System status page, the status bar badge.
5. **Search index page** and the live check.

## What exists (read before writing code)

- **Index status (UI-29):** `IIndexStatusService` / `IndexStatusService` (pending and dead deliveries of the search indexer, oldest pending time) behind `IndexStatusCache`; `GET /api/status/index` (`StatusEndpoints`, any signed-in user); the client's `SystemStatusViewModel` and the status bar (`StatusBarCheck`).
- **Rebuild (SEARCH-3, reworded for OpenSearch in SEARCH-14):** `SearchIndexRebuilder` calls `ISearchSchemaInitializer.ResetAsync` (`OpenSearchIndexInitializer` deletes and recreates the index named `Search:OpenSearch:Index`, default `scrinium`) and then `IOutboxRepository.AddIndexMessagesForAllAsync`. It runs as `dotnet run --project src/Scrinium.Worker -- rebuild-search-index` (`WorkerCommand`) with the Worker stopped. `OpenSearchOptions` has `Shards` and `Replicas`, used only when the index is created.
- **Mapping:** the Worker calls `EnsureSchemaAsync` before its first batch; a field with another type throws and nothing is dispatched until a rebuild (`docker/README.md` troubleshooting).
- **Outbox:** `OutboxDispatcher` (`MaxAttempts` 5, leases, `SKIP LOCKED`), `OutboxDelivery`, the `outbox_dead_letters` view, `OutboxRetention` (7 days), `OutboxSubscriptions` (an event type with no entry throws, so admin events need an entry with no consumers), `OutboxWorkerId`. The indexer takes advisory locks per sheet and bundle (`IIndexWriteLock`, `IndexWriteLockKeys`).
- **Processing:** `IngestionJob` (stage, attempts, `NotBefore`, `LockedUntil`, `LockedBy`, `LastError`, `RejectionReason`), `IngestionJobEvents` (`Received`, `StageFinished`, `RetryScheduled`, `Failed`, `Restarted`, each with a time), so the time of each stage can already be computed. Tika and Gotenberg URLs are only in the processing worker's configuration.
- **Desktop:** the rail's Admin is a planned part (`PlannedFeatures.Admin`, UI-22). `MainWindowViewModel.ActiveArea` switches between Search and Processing (POC-2). The concept's Settings area is `design/ui-revamp/07-settings-users-groups-light.png`: Personal, Organization and System groups; System holds "System status", "Search index", "Audit log" and "Licenses and about".

## Decided at review (the user, 2026-12-22; don't revisit)

1. **Online rebuild into a new index behind an alias.** The Worker builds a fresh index from PostgreSQL while live changes go to both indexes, then the alias moves over in one atomic step. Search stays complete throughout. Changing the shard count is a rebuild. Cancel deletes the new index.
2. **Heartbeats.** Every process (API, Worker, processing worker) writes a row every 30 s with its version, host, start time and the results of its own dependency checks. The API reads them plus its own checks. This shows whether each worker is running and which instance can't reach what.
3. **CHART-1: LiveCharts2 approved** (`LiveChartsCore.SkiaSharpView.Avalonia` 2.2.0, pinned, with `SkiaSharp.HarfBuzz` 3.119.4 pinned beside it, in `Scrinium.Desktop` only). If it fails on Avalonia 12 (text doesn't render, a crash, a build error), fall back to hand-drawn charts without asking again, and note it.
4. **No sampler.** Charts by day come from `IngestionJobs` and `IngestionJobEvents`. The outbox backlog and the processing queue are live charts, kept in memory only while the page is open. Long history and alerts are OPS-3's (Prometheus/Grafana).
5. **Two permissions:** `system.health` (view) and `system.maintain` (rebuild, change index settings, retry dead letters). System administrator gets both.
6. **Probes now:** `/health/live` and `/health/ready` on the API, unauthenticated, status only with no details, built on the same checks.
7. **Dead letters: retry only** (one, a group, or all). Nothing is deleted or discarded.
8. **Mapping out of date: an admin starts the rebuild.** The Worker keeps running, holds back writes to the out-of-date index, still runs rebuilds, and the health page and the status bar say "Rebuild needed". No automatic rebuild.
9. **Extras chosen:** the problems list (with an admin badge in the status bar), failures grouped by reason with stuck jobs, and capacity and drift (disk, database size, versions, migrations, clocks). A diagnostics report is a later item (ADMIN-2).

## Slice 1: Health foundation

1. **Permissions:** add `system.maintain` to POC-3's `Permissions` catalog (XML comment: rebuild the index, change its settings, retry dead letters) and to the System administrator role. `system.health` gets its XML comment (view System status and Search index).
2. **Caller's permissions in the client:** if POC-3 gives the client no way to read the caller's permissions, add `GET /api/me` → `principalId`, `displayName`, `permissions`. The client loads it after sign-in and on token refresh.
3. **Dependency checks** (no new package; see **Choices to review** 1):
   - `IDependencyCheck` (Core): `Name`, `CheckAsync(ct)` → `DependencyCheckResult(Status, Duration, Description, Data)`. `Status` is `Healthy`, `Degraded` or `Unhealthy`. `Data` holds small numbers by name (e.g. `freeBytes`).
   - `DependencyCheckRunner` (Infrastructure): runs a process's checks in parallel, each with a 5 s timeout (a timeout is `Unhealthy`, "No answer within 5 s"). A check slower than `Health:SlowCheck` (1 s) is `Degraded`. A check never throws out of the runner.
   - Checks (Infrastructure, typed `HttpClient`s where they call HTTP; copy `OpenSearchSearchService` for the shape):
     - `PostgresCheck`: `SELECT 1`, plus the latest applied migration;
     - `OpenSearchCheck`: `_cluster/health` (green → healthy, yellow → degraded, red → unhealthy);
     - `BlobStorageCheck`: a cheap read through `IStorageService` (or the client it wraps);
     - `IdentityProviderCheck`, one per configured provider: the OIDC discovery document and its JWKS;
     - `TikaCheck` (`GET /version`), `GotenbergCheck` (`GET /health`).
   - Which process runs which: API → PostgreSQL, OpenSearch, blob storage, identity providers. Worker → PostgreSQL, OpenSearch, index mapping (slice 2), the `NOTIFY` listener connected. Processing worker → PostgreSQL, blob storage, Tika, Gotenberg.
4. **Heartbeats** (Core model, EF, one migration):
   - `ServiceHeartbeat`: `InstanceId` (key, e.g. `OutboxWorkerId`'s format: service, host, process id), `Service` (`Api`, `Worker`, `Processing`), `Host`, `Version` (the assembly's informational version), `StartedAt`, `ReportedAt` (the process's `TimeProvider`), `LastSeenAt` (the database's `now()`, so a process's wrong clock can't hide it), `MigrationId` (the latest migration this build knows), `Checks` (JSON: name, status, duration, description, data), `CurrentWork` (e.g. "Rebuilding the search index", "2 jobs", null when idle).
   - `HeartbeatService` (a hosted service in each of the three processes, `Health:HeartbeatInterval` 30 s): runs the checks and upserts the row. On a clean shutdown it marks the row stopped (`StoppedAt`), so a stopped process isn't reported as silent. Rows not seen for `Health:HeartbeatRetention` (1 day) are deleted by the Worker.
   - `IHeartbeatRepository`: `UpsertAsync`, `MarkStoppedAsync`, `ListAsync`, `PruneAsync`.
5. **Probes** (API): `/health/live` → 200 while the process runs. `/health/ready` → 200 when PostgreSQL, OpenSearch and blob storage answer, otherwise 503. Anonymous, body only `Healthy` or `Unhealthy`. Map them with ASP.NET Core's built-in health checks (`AddHealthChecks`, shared framework), with one adapter that runs the API's `IDependencyCheck`s.
6. **Health API:** `GET /api/admin/health` (needs `system.health`) → `checkedAt`; the API's own checks, run live and cached for 10 s like `IndexStatusCache`; and every heartbeat (service, host, version, started, last seen, silent or stopped, checks, current work). Slice 3 adds `problems` to the same response.

**Done when (slice 1):**
- Unit tests: `DependencyCheckRunner` (timeout → unhealthy, slow → degraded, a throwing check → unhealthy with its message, checks run in parallel); each check against `RecordingHttpMessageHandler` (healthy, degraded where it applies, error status, no answer); `HeartbeatService` (writes a row per interval with the checks; marks the row stopped on shutdown) with `FakeTimeProvider`.
- Repository tests on SQLite; a container test for the heartbeat table and `LastSeenAt` from the database clock.
- API tests: `/health/live` and `/health/ready` answer without a token and show no details, and `ready` gives 503 when a required check fails; `/api/admin/health` gives 403 without `system.health` and lists heartbeats with it; `GET /api/me` if added.
- Definition of done passes, container tests included.

## Slice 2: Search index behind an alias

1. **Alias:** `Search:OpenSearch:Index` (`scrinium`) becomes an **alias**. The concrete indexes are named `<alias>-<yyyyMMddHHmmss>` (time from `TimeProvider`). Search and the indexer go through the alias. On first start the Worker creates the first concrete index and the alias in one `_aliases` request. A concrete index with the alias's name (an old dev stack) stops the Worker with "Reset the dev stack" (breaking changes are allowed; no conversion).
2. **Rebuild model** (Core, EF, same migration as anything else in this slice): `SearchIndexRebuild`:
   - `Id`, `State` (`Requested`, `Building`, `Finishing`, `Done`, `Failed`, `Cancelled`), `TargetIndex`, `Shards`, `Replicas`;
   - `RequestedBy` (principal), `RequestedAt`, `StartedAt`, `FinishedAt`;
   - `Total`, `Done` (bundles and sheets written), `LastKey` (where the backfill resumes), `LastError`;
   - `LockedBy`, `LockedUntil` (a lease, as on ingestion jobs).

   At most one rebuild is active: a partial unique index over the active states.
3. **Running a rebuild** (`SearchIndexRebuildRunner`, Infrastructure; the Worker claims a requested or abandoned rebuild with a lease and renews it):
   1. Create the target index from the current mapping with the chosen shards, **0 replicas** and refresh `-1`, then set `Building`. From now on the indexer writes to the target too (step 4).
   2. **Backfill:** read every bundle and its sheets from PostgreSQL in key order, in batches of 500. Build their documents with the code the indexer uses (no second document builder), and send one `_bulk` per batch to the target, holding the same advisory locks the indexer takes. Save `Done` and `LastKey` after each batch, so a restarted Worker resumes.
   3. Set `Finishing`: restore the chosen replicas and refresh interval, refresh, and wait until the target's health is at least as good as the live index's.
   4. In one `_aliases` request, move the alias from the old index to the target. Delete the old index, set `Done`, and write `SearchIndexRebuildFinished` (system actor).
   5. On an error: `Failed` with the error, the target deleted, the live index untouched. On cancel: `Cancelled`, the target deleted.
4. **Writes during a rebuild:** in each batch, while holding its locks, `SearchIndexConsumer` reads the active rebuild (no cache) and writes every item to the live index and, from `Building` on, to the target too, in the same `_bulk`. A failed item on either index fails the delivery (it is retried).
   - Why this is safe: the backfill and the indexer both read current state from PostgreSQL under the same locks, so neither can write an older state over a newer one. A change committed after the backfill passed a sheet reaches the target through the indexer. Write this down in `docs/ARCHITECTURE.md`.
5. **Mapping out of date** (decision 8): when `EnsureSchemaAsync` finds a field it can't patch, the Worker no longer stops. It reports the index-mapping check as `Unhealthy` ("Field 'x' changed; rebuild the search index") and dispatches nothing to the search indexer, but it keeps claiming rebuilds. A rebuild then backfills the target, the indexer writes only to the target, and after the swap dispatching resumes. Deliveries waiting meanwhile are processed then (the indexer works from current state).
6. **Settings:** replicas (0 or more) and the refresh interval change on the live index (`PUT <alias>/_settings`). The shard count changes only through a rebuild. A rebuild's defaults are the live index's current settings; `OpenSearchOptions.Shards` and `Replicas` are used only for the very first index (see **Choices to review** 3).
7. **The command** `rebuild-search-index` creates a rebuild request and runs it in its own process with the same runner. The Worker may keep running (the lease keeps them apart). Its start line no longer says to stop the Worker.
8. **Admin API** (`AdminSearchIndexEndpoints`):
   - `GET /api/admin/search-index` (`system.health`): alias and concrete index, created at, documents (bundles and sheets) against the `Bundles` and `Sheets` row counts, size on disk, shards, replicas, refresh interval, mapping state, the active rebuild (state, done, total, rate per second), the last 5 rebuilds.
   - `GET /api/admin/search-cluster` (`system.health`): cluster health and name, nodes (name, roles, heap used, disk used and free), shards of Scrinium's indexes (index, shard, primary or replica, state, node), and for an unassigned shard the reason from `_cluster/allocation/explain`, in plain words where known (e.g. "A replica can't be placed on the node that holds its primary").
   - `POST /api/admin/search-index/rebuilds` with `shards` and `replicas` (`system.maintain`) → 202 with the id; 409 while one is active. Writes `SearchIndexRebuildRequested`.
   - `DELETE /api/admin/search-index/rebuilds/{id}` (`system.maintain`) → cancels; writes `SearchIndexRebuildCancelled`.
   - `PUT /api/admin/search-index/settings` with `replicas` and `refreshInterval` (`system.maintain`) → applies them; writes `SearchIndexSettingsChanged` with the old and new values. Replicas above the number of data nodes minus one are allowed but the answer warns that the cluster will stay yellow.
   - Every admin event goes through AUDIT-0's origin in the same transaction as its row change, and gets an `OutboxSubscriptions` entry with no consumers (AUDIT-1 adds one).
9. **Index status for everyone:** `IndexStatus` gets `NeedsRebuild`, so the status bar tells every user "Search index needs a rebuild; new changes wait" instead of only a growing backlog.

**Done when (slice 2):**
- Unit tests: concrete index naming; the runner's steps in order with Moq (create → building → backfill batches with progress and resume from `LastKey` → finishing → swap → delete old), failure and cancel delete the target and leave the alias; the indexer writes to both indexes only while a rebuild is `Building` or `Finishing`; mapping conflict → no dispatch, rebuilds still claimed; the command creates a request and runs it; request validation (shards ≥ 1, replicas ≥ 0, 409 while active).
- Endpoint tests: permissions (`system.health` for reads, `system.maintain` for actions); each action writes its event with the actor.
- Container tests (OpenSearch and PostgreSQL): the first start creates index and alias; a full rebuild while sheets change (a sheet changed during the backfill shows its new state in the new index after the swap, and search through the alias works before, during and after); cancel deletes the target; a replicas change shows in `_settings`; the cluster and allocation-explain answers parse; the one-active-rebuild index.
- `docker/README.md` ("Rebuilding the search index", troubleshooting) and `docs/ARCHITECTURE.md` (the rebuild decision, the Worker line, the glossary: Alias, Rebuild) updated. Dev stack reset noted.
- Definition of done passes, container tests included.

## Slice 3: Queues, failures, capacity and problems

1. **Outbox** (`GET /api/admin/outbox`, `system.health`): per consumer, the pending and dead deliveries, the oldest pending one's age, and deliveries processed in the last hour. Dead letters **grouped by reason**: a pure `ErrorGroups.KeyOf(error)` keeps the first line and replaces ids, numbers and quoted values with placeholders, so "Timeout after 30012 ms on sheet 4f…" and the same error on another sheet are one group. Each group: key, a sample message, count, first and last seen, message types.
   - `GET /api/admin/outbox/dead-letters?group=&cursor=` lists them (delivery id, message type, the bundle or sheet id, attempts, error, created).
   - `POST /api/admin/outbox/dead-letters/retry` with delivery ids, a group key, or `all` (`system.maintain`): sets attempts to 0 and makes them claimable now, then signals the Worker. Writes `OutboxDeliveriesRetried` with the count and how they were chosen.
2. **Processing queue** (`GET /api/admin/processing`, `system.health`):
   - jobs per stage: waiting, running (leased) and backing off; the oldest waiting job's wait; running jobs per processing worker instance (matches the heartbeats);
   - **stuck jobs:** a job whose lease ran out at least `Health:Thresholds:LeaseLossesStuck` (2) times, or waiting longer than `Health:Thresholds:JobWaitWarning` (15 min). Count lease losses with a new `IngestionJobEventKind.LeaseLost`, written when a claim takes a job whose lease had run out (it also shows in the upload's timeline);
   - **failures by reason:** failed jobs of the last 7 days grouped by failed stage and `ErrorGroups.KeyOf(LastError)`, with count and first and last seen. A link opens Processing filtered to Failed.
   - File names are not in this response (POC-3 decision: the System administrator doesn't read content). Check that no write path puts a file name into `LastError` or an outbox error; fix the ones that do.
3. **Capacity and drift** (in `GET /api/admin/health`):
   - OpenSearch disk per node against the cluster's disk watermarks (low, high, flood stage, read from `_cluster/settings?include_defaults=true`);
   - PostgreSQL database size and its five largest tables;
   - blob storage free space if SeaweedFS reports it through what the app already talks to; otherwise leave it out and add a PLAN item (note it in **Decided during build**);
   - **drift** from the heartbeats: live instances on different versions; a `MigrationId` that isn't the database's latest applied migration (a process older or newer than the database); a clock off by more than `Health:Thresholds:ClockSkew` (10 s) from the database's (tokens allow 30 s).
4. **Problems:** a pure `HealthProblemDetector.Detect(HealthSnapshot snapshot, HealthThresholds thresholds, DateTimeOffset now)` returns `HealthProblem(Code, Severity, Title, Explanation, Action, Since)`, worst first. `Severity` is `Critical` or `Warning`. `Action` names the fix the client offers: `StartRebuild`, `RetryDeadLetters`, `OpenProcessing`, `OpenSearchIndex`, `OpenServices` or none. The texts are written for an admin who doesn't know Scrinium's insides (say what it means for users, then what to do), and stay industry-neutral. The first list (defaults in `Health:Thresholds`):

   | Code | When | Severity |
   |---|---|---|
   | `no-instance` | no live Worker, or no live processing worker | Critical ("Uploads won't be processed") |
   | `instance-silent` | an instance not seen for 3 heartbeat intervals and not stopped | Warning (Critical if it was the last of its service) |
   | `dependency-down` | a check `Unhealthy` | Critical |
   | `dependency-slow` | a check `Degraded` | Warning |
   | `index-needs-rebuild` | the mapping check failed | Critical → `StartRebuild` |
   | `index-behind` | oldest pending delivery older than 5 min (Critical above 30 min) | Warning |
   | `index-mismatch` | nothing pending, no rebuild running, and the index's bundle or sheet count differs from PostgreSQL's | Warning → `OpenSearchIndex` ("A rebuild fixes it") |
   | `dead-letters` | any dead delivery | Warning → `RetryDeadLetters` |
   | `cluster-yellow` / `cluster-red` | cluster health; on a single node with replicas above 0 the text says to set replicas to 0 | Warning / Critical |
   | `disk-watermark` | a node above the low watermark (Critical above high) | Warning |
   | `jobs-stuck` | any stuck job | Warning → `OpenProcessing` |
   | `failure-spike` | more than 10 failed uploads and over 20 % of the uploads in the last hour | Warning |
   | `version-drift`, `migration-mismatch`, `clock-skew` | as in step 3 | Warning, Critical, Warning |
   | `rebuild-failed` | the latest rebuild failed | Warning → `OpenSearchIndex` |

   `Since` is the earliest time the evidence shows (e.g. the oldest dead letter, the last heartbeat), not when the page first saw it. `GET /api/admin/health` adds `problems`. A small `GET /api/admin/health/summary` (`system.health`) returns only the counts by severity, for the status bar.

**Done when (slice 3):**
- Pure tests: `ErrorGroups.KeyOf` (ids, numbers and quotes replaced; different messages stay apart; empty and null); `HealthProblemDetector`, one test per code at and just past each threshold, ordering by severity, `Since`, and an all-clear snapshot giving none.
- Repository and endpoint tests: grouping, dead-letter retry by ids, group and all (with its event and actor), 403s without the permissions, stuck jobs and failures by reason, no file names in the responses.
- Container tests: the dead-letter retry SQL, `LeaseLost` written on a reclaim, the database size and largest tables query, the watermark settings parse.
- Definition of done passes, container tests included.

## Slice 4: CHART-1 and System status

1. **CHART-1:** add `LiveChartsCore.SkiaSharpView.Avalonia` 2.2.0 and `SkiaSharp.HarfBuzz` 3.119.4 to `Scrinium.Desktop`, both pinned. Notices in `third-party/`. One chart drawn in a headless test with text, screenshot looked at, light and dark. On failure, use the fallback (decision 3). `Scrinium.Client` view models expose chart data as plain records; only the views know the library.
2. **Chart data** (`system.health`; the client sends its IANA time zone, `tz`, checked with `TimeZoneInfo`, so days are the admin's days):
   - `GET /api/admin/stats/uploads?days=14&tz=` → per day: uploads, done, failed, still running;
   - `GET /api/admin/stats/stage-times?days=7&tz=` → per stage: median and 95th percentile seconds, and the count. A stage's time is from the job's previous event to its `StageFinished`, computed in PostgreSQL (`percentile_cont`); container test.
3. **Settings area** (`ActiveArea.Settings`; the shell as in POC-2):
   - The rail's Admin is enabled for callers with `system.health`. For everyone else it stays the planned part (UI-22).
   - A left navigation as in the concept. Enabled: **System status** and **Search index** (ADMIN-1). Every other entry is a planned part with its PLAN item: Preferences (PREF-1), Notifications (NOTIFY-1), Saved searches (SEARCH-18), Users and groups, Roles and permissions (UI-22), Tags (LATER-1), Document types (ING-2), Fields (FIELD-1), Access rules (SEC-5), Retention and legal hold (RET-1), Import sources (IMPORT-1), Workflows (LATER-2), Audit log (AUDIT-2). Leave out an entry with no open PLAN item behind it (e.g. "Licenses and about" unless HELP-1 or a LIC item covers it; note what you chose).
   - Update `PlannedFeatures.Admin`: the rail's tooltip for non-admins stays UI-22.
4. **System status page** (`Scrinium.Client` `SystemHealthViewModel`, `Scrinium.Desktop` `Views/Settings/SystemStatusView.axaml`):
   - **Problems** at the top, worst first: severity icon, title, explanation, "since …", and the action's button (opens Search index, Processing filtered to Failed, the dead-letter retry, or scrolls to the service). With no problems: "Everything looks fine", with the time of the last check.
   - **Services:** one row per instance (service, host, version, started, last seen, current work), its checks as chips (hover: description, duration, data). Silent and stopped instances are shown as such. Version or migration drift is marked on the row.
   - **Live chart:** search index backlog and jobs waiting and running, over the last 30 minutes, from polling `GET /api/admin/health` every 5 s while the page is shown (kept in memory; cleared when the page closes).
   - **Uploads per day** (done and failed, stacked bars, 14 days) and **time per stage** (median and 95th percentile per stage, 7 days).
   - **Processing:** the queue by stage, the oldest wait, stuck jobs (Open in Processing), failures by reason.
   - **Outbox:** backlog, oldest, processed per hour, dead letters by reason, each with Retry, and Retry all. Retry buttons are disabled without `system.maintain` (tooltip says why), and ask for confirmation.
   - **Capacity:** disk per node with its watermarks, database size and largest tables.
   - Polling stops while the page is hidden or the user is signed out, as on the Processing screen.
5. **Status bar:** for callers with `system.health`, a badge "2 problems" (red with a critical one, amber otherwise) from `GET /api/admin/health/summary` every 30 s; clicking opens System status. Hidden when there are none and for everyone else. The index item shows `NeedsRebuild` (slice 2) for everyone.

**Done when (slice 4):**
- CHART-1 done as in its PLAN line.
- View model tests (Moq `IScriniumApiClient`): problems and their actions, services with silent and stopped rows, live chart points added per poll and capped at 30 minutes, polling stops when hidden, retry disabled without `system.maintain`, the badge's counts and colour.
- `MainWindowTests`-style headless tests with real clicks: Admin enabled only with `system.health`, the Settings navigation (planned entries disabled with their tooltips), the System status page with a problem and with none, screenshots looked at (light and dark).
- Endpoint tests for the stats (days, time zone, a bad time zone → 400) and a container test for the stage-time SQL.
- Definition of done passes, container tests included.

## Slice 5: Search index page and live check

1. **Search index page** (`SearchIndexViewModel`, `Views/Settings/SearchIndexView.axaml`):
   - **Index:** alias → concrete index, created, documents against PostgreSQL's counts (bundles, sheets), size, mapping state ("Up to date" or "Rebuild needed", with why).
   - **Settings:** shards (read-only, "changes with a rebuild"), replicas and refresh interval editable (Apply, with confirmation; a hint when replicas can't be placed on the cluster's nodes).
   - **Cluster:** health, nodes (roles, heap, disk with watermarks), shards with unassigned reasons in plain words.
   - **Rebuild:** a button opens a dialog with shards and replicas (the live index's values), the number of bundles and sheets it will write, and "Search keeps working; changes made meanwhile are kept". While running: state, a progress bar (done of total), rate, Cancel (with confirmation). The last 5 rebuilds with who started them, when, how long and the result.
   - Actions are disabled without `system.maintain`.
2. **Live check `system-health`** (copy `ThumbnailStripCheck`; register in `Program.Checks`):
   - `user` signs in: the rail's Admin is disabled.
   - `admin` signs in, uploads a document, opens Admin → System status: the API, Worker and processing worker rows show with healthy checks, the charts are drawn, no `no-instance` problem.
   - Opens Search index, starts a rebuild with the defaults, searches for the uploaded document while the rebuild runs (still found), waits for `Done`, and checks that the concrete index name changed, the document is still found, and the index's sheet count equals PostgreSQL's.
   - Screenshots of both pages looked at.

**Done when (slice 5):** view model tests (rebuild dialog defaults, progress, cancel, settings apply, disabled without `system.maintain`); headless view tests with real clicks and screenshots; the live check passes on the dev stack with its screenshots looked at; ADMIN-1's and CHART-1's planned parts enabled and their `PlannedFeatures` entries removed; the Definition of done passes, container tests included.

## Out of scope

- A diagnostics report to copy or save for support (ADMIN-2, new).
- A sampler table and history beyond what jobs and events hold; alerts and notifications (OPS-3, NOTIFY-1).
- Probes for the Worker and processing worker (they have no HTTP endpoint; OPS-3 and OPS-7 decide), OpenTelemetry, rate limiting (OPS-3).
- An id-by-id comparison of the index against PostgreSQL; the counts and `index-mismatch` stand in for it.
- Deleting or discarding dead letters; cancelling an upload; releasing a job's lease by hand (leases run out by themselves).
- Changing OpenSearch cluster settings other than Scrinium's index's replicas and refresh interval (e.g. watermarks, node roles).
- The rest of the Settings area (UI-22), the audit log and its screen (AUDIT-1, AUDIT-2).
- A web client view; `Scrinium.SearchBenchmark` (it creates its own indexes).

## Choices to review

Made by this spec without asking; the user reviews them with the spec:

1. **Own `IDependencyCheck` instead of a health-checks package.** The Worker and processing worker aren't ASP.NET apps, and `Microsoft.Extensions.Diagnostics.HealthChecks` isn't pre-approved. The API adapts the same checks to ASP.NET Core's built-in health checks for the probes, so OPS-3 builds on them.
2. **The old index is deleted right after the swap.** Keeping it for a rollback costs disk at the worst time; a rebuild can always be run again.
3. **The live index is the source of truth for replicas and refresh interval;** configuration is used only for the first index. Otherwise a restart would undo an admin's change.
4. **The backfill reads PostgreSQL directly** instead of queuing every sheet through the outbox. A rebuild then doesn't flood the outbox, can show progress and resume, and the live index isn't written twice.
5. **Thresholds in configuration** (`Health:Thresholds`) with the defaults above, not editable in the app yet.
6. **Lease losses become a job event** (`LeaseLost`) so stuck jobs can be counted and the upload's timeline shows them.
7. **No time-left estimate** for a rebuild, only progress and rate (as on the Processing screen).
8. **The Admin rail opens for `system.health` only** until UI-22 gives other admins pages.

## Decided during build

1. **Health checks package (reverses Choice 1, the user, 2026-12-23).** `Microsoft.Extensions.Diagnostics.HealthChecks` is approved (`AGENTS.md`, Boundaries). The checks are `IHealthCheck`s registered with `AddHealthChecks()` in all three processes, each with `Health:CheckTimeout` (`ScriniumHealthChecks`, made by `AddScriniumHealth`). `HealthCheckService` runs them in parallel; `HealthReportMapper` applies the slow limit (healthy over `Health:SlowCheck` → degraded) and turns the report into the `CheckedDependency` records a heartbeat stores (Core has its own `CheckStatus`, so Core needs no package). No own check interface or runner.
2. **Probes** use the `ready` tag (`DependencyCheckNames.ReadyTag`) on PostgreSQL, OpenSearch and blob storage; `HealthProbes` writes only `Healthy` (200, degraded included) or `Unhealthy` (503). They run the checks on each call, not through the 10 s cache (the health page uses `DependencyCheckCache`).
3. **Instance id** is the process's `OutboxWorkerId` (machine name and a GUID), the value it already puts on leases, so a job's `LockedBy` (`<id>/<slot>`) matches a heartbeat. The API makes one too.
4. **Heartbeat times are `DateTime` (UTC)**, not `DateTimeOffset`, so the SQLite tests can compare them. `LastSeenAt` and `StoppedAt` come from `SELECT now()` on PostgreSQL; on SQLite the `TimeProvider` stands in.
5. **`CurrentWork`** of the processing worker counts its slots while they claim and work (a claim that finds nothing takes milliseconds); the Worker's activity is set by the rebuild runner.
6. **API tests** don't run the heartbeat service (it would share the in-memory SQLite connection with the test); tests seed heartbeat rows. Their checks are replaced with fixed ones (`FixedDependencyCheck`).
7. **First index and alias in one request.** On a node with no alias the initializer creates `scrinium-<time>` with `"aliases": {"scrinium": {}}` in its create body, so there is never an index without the alias. A concrete index already named like the alias (data from before slice 2) stops the Worker with "Reset the dev stack"; there is no migration (development phase).
8. **Backfill chunks of at most 500 sheets** (`SearchIndexRebuildRunner.SheetsPerChunk`): reads 500 bundles at a time by key, then copies runs of bundles holding at most 500 sheets, each under its own advisory locks. One lock per sheet and bundle, and PostgreSQL's shared lock table holds about 6,400 by default, so a whole read's locks at once could run out. A bundle with more sheets is a run of its own.
9. **Rebuilds count sheets** (`Total`, `Done`, rate); bundles are counted only for the index page.
10. **Entity transition methods** (`SearchIndexRebuild.Claim`, `StartBuilding`, …) mirror the repository's `ExecuteUpdate` SQL, which is the real path (filtered by the lease, so a Worker whose lease ran out changes nothing). The methods keep the rules in one readable place and drive the unit tests' fakes.
11. **A `SearchIndexRebuildFinished` event is written for every end** (done, failed, cancelled) with the outcome and error, beside the requested and cancelled events.
12. **The command has no shards or replicas options:** `rebuild-search-index` keeps the live index's settings (the API takes `shards` and `replicas`). It requests a rebuild or joins the active one, runs it when it can claim it, and otherwise follows it every 2 s until it ends.
13. **Holding back writes is a consumer gate** (`IOutboxConsumerGate`, `SearchIndexerGate`): while the Worker's `SearchMappingState` is out of date the dispatcher doesn't claim the indexer's deliveries, so they keep their attempts. Once a rebuild is building the gate opens and the indexer writes to the new index only (`IndexTargets.For`). Unknown (not checked yet) is closed. The Worker re-checks the mapping each loop and logs the problem once.
14. **Sheets the backfill can't build** (a missing source file) are skipped and logged, not a failed rebuild; the indexer fails the same sheets as dead letters.
15. **One active rebuild** is a partial unique index written as raw SQL in the migration (`IX_SearchIndexRebuilds_OneActive`); SQLite tests rely on the repository's check before the insert.
16. **Target names are free names.** Names are to the second, so the runner takes the first `scrinium-<time>` from now on that no index has (up to 60 s ahead). Otherwise a rebuild started in the same second the first index was made would name the live index. A failed or cancelled rebuild never deletes the index the alias points at, and a `Finishing` rebuild whose target is already live (a Worker stopped after the swap) finishes as done. Found by the container test.
17. **`NeedsRebuild` on `GET /api/status/index`** comes from the newest running Worker's `Index mapping` check in its heartbeat (`IndexMappingReport`); the status bar says "Search index needs a rebuild; new changes wait".
18. **Dev stack reset after slice 2 (2026-12-23):** `.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`, because the index now sits behind an alias.
19. **One Definition of done run for slices 3 to 5 (the user, 2026-12-23):** to save tokens, the full sequence runs once after slice 5; in between only the touched projects are built and tested.
20. **Dead letters are grouped in memory.** `ErrorGroups.KeyOf` is C#, so the repository reads every dead delivery (`ListDeadLettersAsync`) and the API groups, filters by group and pages them (`DeadLetterCursor`, opaque Base64Url JSON). Retention keeps the table small (7 days of processed events; dead ones stay until retried). Retry by group picks the keys in memory and updates by id.
21. **Retry wakes the Worker with `pg_notify('scrinium_outbox', '')`** in the retry's transaction, since the insert trigger doesn't fire on an update. The retry, its event (`OutboxDeliveriesRetried`, payload `DeadLettersRetried`) and the notify commit together (`DeadLetterRetryService`). The event is written even when nothing was retried.
22. **Type names end in `Backlog`, not `Queue`** (CA1711): `ProcessingBacklog`, `StageBacklog`; the reader keeps `IProcessingQueueReader`.
23. **`LeaseLost`** is written by the claim when the row still names a holder (releasing a job clears `LockedBy`, so a holder left behind means the lease ran out). The claim and the event commit together; the PostgreSQL claim is a CTE returning the previous holder. Lease losses before the job's last `Restarted` don't count. The timeline shows "<stage>: The processing worker stopped answering; picked up again".
24. **Waiting since** is the later of `NotBefore` and the expired `LockedUntil`. Failures by reason use `UpdatedAt` of failed jobs (7 days); the failure spike compares the last hour's uploads (by `CreatedAt`) with how many of them failed.
25. **File names kept out of job errors:** the split stage's "No pages were found in the file." (`SplitStage.NoPagesMessage`, it used to name the file) and the renderer's standard error, whose tail becomes the error, no longer names the file. Failures show only the key (quoted values replaced), stuck jobs no error at all.
26. **The index's bundle count is compared with bundles that have sheets** (`CountBundlesAsync` now counts only those; an empty bundle of a failed upload has no document in the index), and only up to 40,000 bundles (the cardinality precision); sheets are always compared.
27. **Blob storage free space is left out:** the app talks only to the SeaweedFS filer, which doesn't report it. PLAN item ADMIN-3 added.
28. **Problems, in detail:** `dependency-*` are grouped by check name across the API and the live instances (silent instances' checks are stale and ignored); the index-mapping check becomes `index-needs-rebuild`, not `dependency-down`, and suppresses `index-behind`; an OpenSearch check problem is left out while the cluster is yellow or red (its own problem). `index-needs-rebuild` offers Open Search index instead of Start rebuild while a rebuild runs. `Since` for dependency problems is the reporting heartbeat's (or the API check's) time.
29. **The health snapshot reads OpenSearch best-effort:** an unreachable cluster leaves the search part empty (its check reports the outage) instead of failing `GET /api/admin/health`. `ISystemHealthService.ProblemsOf` runs the detector with `Health:Thresholds` and the clock. The summary builds the whole snapshot (no extra cache).
30. **LiveCharts2 runs on Avalonia 12.2.2 as is:** `LiveChartsCore.SkiaSharpView.Avalonia` 2.2.0 with `SkiaSharp.HarfBuzz` 3.119.4 pinned beside it builds clean, with no fallback needed (HarfBuzzSharp resolves to 8.3.1.5 for some packages; both versions are in `third-party/README.md`). Text renders in light and dark (headless screenshots and the live check). Animations are off; `HealthCharts` maps the view models' plain records to series in the view, and theme colors come from the app's brushes (`ChartColors`). Count axes keep a 0 to 5 scale while every value is under 5 (`HealthCharts.CountTop`), and the live lines draw a dot per poll, so an idle stack's chart isn't a bare line on 0.
31. **Uploads per day and time per stage are computed in PostgreSQL** (`UploadStatsRepository`: `AT TIME ZONE @zone` days, `count(*) FILTER`, `percentile_cont` over `lag()` of `StageFinished` events). SQLite tests compute the same in memory (`Percentiles.Continuous` matches `percentile_cont`). The client sends its IANA zone (`tz`, UTC by default); a day that starts in a DST gap starts at the next valid quarter hour (`StatsPeriod`). Days: 1 to 90.
32. **Rebuild rows name who started them:** `requestedByName` was added to the rebuild response (resolved through `IPrincipalRepository`), so "Last rebuilds" shows a name, not a GUID.
33. **Confirmations are inline bars** in the pages (retry dead letters, apply index settings, cancel a rebuild); the rebuild dialog is an overlay in the Search index page. No dialog service.
34. **Two Admin buttons on the rail:** `Planned.Feature` can't be taken back from a control, so the planned `RailAdmin` (shown without `system.health`) and the working `RailSettings` (with it) are separate buttons. The Settings nav lists the area's later pages as planned parts naming their items; "Licenses and about" names HELP-1.
35. **Stuck jobs open the Processing screen's In progress tab** and failure groups its Failed tab (`SettingsViewModel.ProcessingRequested`); "Show services" scrolls to the services card.
36. **The live chart's times use the clock's time zone** (`LivePoint.LocalAt`), like the rest of the page, not the machine's.
37. **The status bar's problem badge** polls the summary every 30 s, only for users with `system.health`, and opens System status.
38. **The live check `system-health` uses the second dev user:** the window signs in as `user` (Admin planned), and a second headless window on the witness's own services signs in as `admin` (`LiveWitness.ViewModel`, `LiveSession.For`). It waits up to two heartbeats for every live service's checks to turn healthy (a Worker reports "not checked yet" until its next heartbeat) and lets LiveCharts' own redraw timer run before screenshots.
39. **No `PlannedFeatures` entries to remove:** none existed for ADMIN-1 or CHART-1. The Admin entry now describes UI-22's pages.
