# ADMIN-3: Blob storage health on System status

**PLAN item:** Backlog §1 "Features": ADMIN-3. **Status:** ready. Written 2026-12-24. The user's answers are in **Decisions already made**. One session, no slices. Anything still unclear during the build is decided the way that best fits those decisions and noted under **Decided during build** at the end of this file.

**Goal:** An admin with `system.health` sees how blob storage is doing: whether it accepts writes, how full each SeaweedFS disk is, whether a disk has errors, and how much Scrinium has stored. They are warned before uploads start failing. The write check and the stored files totals work for every S3 store; the disk numbers are for SeaweedFS.

**What exists (read before writing code):**
- `BlobStorageCheck` (`src/Scrinium.Infrastructure/Health/Checks/`) only reads a key that doesn't exist. A full store still answers reads, so it looks healthy while every upload fails.
- `ScriniumHealthChecks` registers the checks. The API's are run by `HeartbeatService` (every 30 s) and by the health page through `DependencyCheckCache` (10 s).
- `SystemHealthService` builds `HealthSnapshot`; `HealthProblemDetector` (pure) turns it into problems. `Disks` is the model for the space problem.
- `HealthOptions` (section `Health`) holds `HealthThresholds` (`Health:Thresholds`).
- `IDatabaseStatsReader` / `DatabaseStatsRepository`. `SourceFile` has `SizeBytes` and `ConvertedFromId`.
- `AdminHealthResponse` and `CapacityResponse` (API), `HealthReport` (client) and its `IsComplete` in `ScriniumApiClient`, `SystemHealthViewModel.ShowRows`, and the `CapacityCard` in `Views/Settings/SystemStatusView.axaml`.
- SeaweedFS 4.58 runs as one process, in `docker-compose.yml` and in `tests/Scrinium.Containers.Tests/SeaweedFsFixture.cs`.

**Measured on `chrislusf/seaweedfs:4.58`, 2026-12-24** (throwaway containers, one with a 300 MB disk filled until it refused writes):

| Source | What it gives |
|---|---|
| Master `/dir/status` (the PLAN item's idea) | Volume **slots** (`Max`, `Free`), no bytes. Lists volume servers by addresses that are internal to the container. |
| Volume server `/status`, port 8080 | Bytes per disk, but the port also reads and writes blobs without S3 keys. The read-only public port (`-port.public`) answers 400. |
| `-metricsPort`, `/metrics` | Bytes per disk, plus fault signals. Other paths answer 404, so no blobs are exposed. |

The metrics used, as SeaweedFS writes them:
```text
SeaweedFS_volumeServer_resource{name="/data",type="all"} 1.081101176832e+12
SeaweedFS_volumeServer_resource{name="/data",type="avail"} 9.97657644032e+11
SeaweedFS_volumeServer_resource{name="/data",type="free"} 1.008468656128e+12
SeaweedFS_volumeServer_resource{name="/data",type="used"} 7.2632520704e+10
SeaweedFS_volumeServer_disk_error_status{name="/data",type="error"} 0
SeaweedFS_volumeServer_io_quarantine{kind="volume"} 0
SeaweedFS_volumeServer_io_quarantine{kind="ec_shard"} 0
SeaweedFS_volumeServer_read_only_volumes{collection="",type="isDiskSpaceLow"} 0
SeaweedFS_volumeServer_read_only_volumes{collection="",type="IsReadOnly"} 0
```
- `avail` is `free` minus SeaweedFS's reserve (`-volume.minFreeSpace`, 1% by default): the space left before the server makes its volumes read-only.
- The numbers lag: they had not changed right after 120 MB of writes, and had by the next look 73 s later.
- `read_only_volumes` is missing until the server holds volumes.
- **Writes can fail with space left.** Uploads got a 500 ("No writable volumes and no free volumes left") with 28 MB still `avail` and `isDiskSpaceLow` 0, because the volume slots had run out. Disk numbers alone can't promise that writes work, which is why there is also a write check.

## Decisions already made (don't revisit)

By the user, 2026-12-24:

1. **Disk numbers come from the volume servers' metrics port**, from a configured list of URLs. This replaces the PLAN item's `/dir/status` and `/status`: the first has no bytes, and the second would put the API on a port that can read, write and delete blobs without keys. Accepted cost: an admin adds each new volume server to the list.
2. **Three kinds of insight:** disk space, storage faults, and the number and size of the files Scrinium stored (from PostgreSQL, so for every store).
3. **A write check on any S3 store, every 5 minutes**, from the API. It overwrites one tiny blob under a fixed key. On a versioned bucket that leaves about 288 tiny versions a day per API instance, until the bucket's lifecycle rule removes them. It can be turned off.
4. **Space problems at 85% (warning) and 95% (critical) used**, configurable, measured against what SeaweedFS can fill before it turns read-only.

Settled while writing the spec:

5. **Used share = `used ÷ (used + avail)`**, so 100% is the moment SeaweedFS stops writing, not the moment the disk is full.
6. **Per disk, never summed.** Two directories on one disk would be counted twice, and one full server matters even when others have room.
7. **Read-only volumes are not a fault by themselves.** Admins seal volumes, and tiered volumes are read-only by design. Only `isDiskSpaceLow` above 0 counts as a problem (critical). The `IsReadOnly` count is shown as information.
8. **The write check never affects `/health/ready`.** With storage full, search and viewing still work, so the API must stay in rotation. It is a separate check without the ready tag.
9. **After a failed write, try again on the next run** (at most every 30 s) instead of after 5 minutes, so a repaired store turns healthy quickly.
10. **The probe blob is never deleted.** A delete needs another request and leaves a delete marker on versioned buckets.
11. **The metrics URL is not in `appsettings.json`**, only in `appsettings.Development.json`. As a base default, a customer on AWS S3 would inherit a localhost URL and see a false problem.
12. **No new packages.** The parser for the Prometheus text format is about 50 lines, and the .NET Prometheus packages write metrics rather than read them.
13. **No history, no "full in N days" estimate, no chart.** Nothing here stores time series (ADMIN-1's decision; OPS-3 is the place for that).
14. **No EF model change or migration, no index rebuild, no dev data reset.** `up.ps1` recreates the SeaweedFS container with the new command; its data volume stays.

## Settings

| Setting | Default | Meaning |
|---|---|---|
| `Storage:SeaweedFS:MetricsUrls` | empty | One full URL per volume server, e.g. `http://volume-1:9327/metrics`. Empty: no disk numbers. API only. |
| `Health:StorageWriteInterval` | `00:05:00` | How often the API tests writing. `00:00:00` turns the check off. |
| `Health:Thresholds:StorageSpaceWarningPercent` | `85` | Used share that is a warning. |
| `Health:Thresholds:StorageSpaceCriticalPercent` | `95` | Used share that is critical. |

A bad setting stops the API at startup with an `InvalidOperationException` that names it:
- a metrics URL that isn't absolute `http`/`https`, or that contains a user name or password;
- a negative interval;
- thresholds outside 0–100, or a warning above the critical one.

Repeated URLs are read once.

## Changes

1. **Core, `Health/`** (records, one per file, documented).
   - `BlobStorageDisk(string Directory, long UsedBytes, long AvailableBytes, bool HasErrors)` with `double UsedPercent` (decision 5; 0 when both are 0).
   - `BlobStorageServer(string Address, IReadOnlyList<BlobStorageDisk> Disks, int ReadOnlyVolumes, int LowSpaceVolumes, int QuarantinedVolumes, string? Error)`. `Address` is the URL's host and port. `Error` is set, with no disks, when the metrics couldn't be read.
   - `StoredFiles(long Uploaded, long UploadedBytes, long Conversions, long ConversionBytes)`.
   - `BlobStorageHealth(IReadOnlyList<BlobStorageServer> Servers, StoredFiles Stored)`.
   - Enum `StorageSpaceLevel`: `Fine`, `Warning`, `Critical`. `HealthThresholds` gets the two percentages and `StorageSpaceLevel LevelOf(BlobStorageDisk disk)` (at or above counts), so the detector and the API can't disagree.
   - `HealthSnapshot` gets `BlobStorageHealth? BlobStorage { get; init; }`.
   - `DependencyCheckNames.BlobStorageWrites = "Blob storage writes"`, not in `Readiness`.
   - Interfaces: `IBlobStorageHealthReader` with `Task<BlobStorageHealth> ReadAsync(CancellationToken ct = default)`; `IDatabaseStatsReader` gains `Task<StoredFiles> GetStoredFilesAsync(CancellationToken ct = default)`.

2. **Problems** (`HealthProblemDetector`, `HealthProblemCodes`). Action `None`, since `CheckedAt`, except where noted.

   | Code | Severity | When | Title |
   |---|---|---|---|
   | `storage-not-writable` | Critical | The API's write check is unhealthy and its "Blob storage" check isn't | "Files can't be stored" |
   | `storage-space` | Critical, or Warning | One per server: its worst disk level, or `LowSpaceVolumes` > 0 (critical) | "Blob storage on {address} is running out of space" |
   | `storage-disk-error` | Critical | One per server: a disk with `HasErrors`, or `QuarantinedVolumes` > 0 | "Blob storage on {address} has disk errors" |
   | `storage-metrics` | Warning | One per server with an `Error`, unless the API's "Blob storage" check is unhealthy | "Free space on {address} is unknown" |

   The explanations say what it means for users, then what to do, like the existing ones:
   - Not writable: "Uploads fail, and pages can't be prepared for viewing; stored files can still be opened." Then the check's description, then "Check that the store has free space, and that Scrinium's keys may write to the bucket."
   - Space: names each disk at or past the warning, e.g. "/data is 96% used, 12 GB left". Then "At 100% SeaweedFS stops taking files, so uploads fail." (or, with `LowSpaceVolumes` > 0, "SeaweedFS has already made volumes read-only."), then "Free disk space or add a volume server."
   - Disk errors: names the disks and the quarantined count. "Some files may be unreadable. Check the disk and the SeaweedFS log, and restore from a replica or a backup if needed."
   - Metrics: the error, then "Files are not affected, but Scrinium can't warn before the disk is full. Check Storage:SeaweedFS:MetricsUrls and the server's -metricsPort."

   `Dependencies` leaves out an **unhealthy** "Blob storage writes" check, because it has its own problem (or "Blob storage doesn't answer" already covers it). A degraded one stays an ordinary `dependency-slow`.

3. **Write check** (`Infrastructure/Health/`).
   - `BlobWriteProbe` (`sealed`, singleton): `(IStorageService storage, TimeProvider time, IOptions<HealthOptions> options)`.
     - It remembers the last result. A success is reused for `StorageWriteInterval`; a failure is not reused (decision 9). A `SemaphoreSlim` lets concurrent callers share one write, as in `DependencyCheckCache`.
     - One write: `PutBlobAsync("health-check/write-probe", …, "text/plain")` with the constant text `Scrinium write check`. No host names or times in the content.
     - It stops the write itself after `CheckTimeout`, with a linked token source on `time`, so the S3 client's own retries (up to 4 × 60 s) can't hold it. A timeout is the failure "No answer within 5 s." Cancellation by the caller is rethrown and not remembered.
     - An `HttpRequestException` is a failure with its message. `S3StorageService` already names the operation, bucket and error code, never the keys.
   - `BlobStorageWriteCheck : IHealthCheck` maps the result: healthy "Wrote a test file in 40 ms."; degraded when the write took longer than `SlowCheck`, for as long as that result is kept; unhealthy with the failure.
   - `ScriniumHealthChecks` takes the `HealthOptions` instead of only the timeout, and gains `AddBlobStorageWrites()`. That registers the probe and the check without tags, with `CheckTimeout` plus 5 s, so the probe's own timeout comes first. With an interval of zero it registers nothing.
   - `Scrinium.API/Program.cs` adds it after `AddBlobStorage`. The processing worker doesn't.

4. **SeaweedFS metrics** (`Infrastructure/Storage/SeaweedFS/`, new).
   - `PrometheusText.Parse(string text)`: pure; returns `PrometheusSample(string Name, IReadOnlyDictionary<string, string> Labels, double Value)`.
     - Skips blank lines and `#` lines; reads label escapes (`\\`, `\"`, `\n`), an optional timestamp, exponents, `NaN` and `±Inf`.
     - Skips a line it can't read rather than failing.
   - `SeaweedFsMetrics.ToServer(string address, IReadOnlyList<PrometheusSample> samples)`: pure.
     - One disk per `name` that has both `used` and `avail`, ordered by name.
     - `read_only_volumes` is summed over collections, `io_quarantine` over kinds. A missing fault metric counts as 0. A value that isn't finite or is below 0 counts as missing.
     - Without any disk, `Error` is "It answered without disk numbers; is it a volume server's metrics port?".
   - `SeaweedFsOptions` (`Storage:SeaweedFS`) with `MetricsUrls`, and a `Read` that checks it (see Settings).
   - `SeaweedFsMetricsReader`: an `HttpClient` from the factory; reads all URLs in parallel, results in the configured order.
     - 2 s timeout per server, no retry, no redirects, at most 4 MB per answer.
     - A network error, timeout, non-2xx status or oversized answer becomes that server's `Error` in plain words (e.g. "It answered 404."). One bad server never hides the others.
   - `BlobStorageHealthReader : IBlobStorageHealthReader` joins the servers and `GetStoredFilesAsync`.
     - Servers are cached for **30 s** (SeaweedFS refreshes them more slowly than that) and stored files for **5 minutes** (the query reads all of `SourceFiles`). The page polls every 5 s, for every admin.
     - Both use a new `TimedCache<T>` (`Infrastructure/Health/`, singleton per type), shaped like `DependencyCheckCache`: concurrent callers share one read, and a failed read isn't cached. Leave `DependencyCheckCache` as it is.
   - An `AddBlobStorageHealth(this IServiceCollection, IConfiguration)` extension registers all of it; only the API calls it.

5. **Snapshot and database.**
   - `SystemHealthService` takes `IBlobStorageHealthReader` and sets `BlobStorage`. The reader's `HttpClient` failures never reach it.
   - `DatabaseStatsRepository.GetStoredFilesAsync`: one `AsNoTracking` query grouped by `ConvertedFromId == null`, with count and sum of `SizeBytes`; zeros for an empty table. Files of failed uploads count too, because they use storage.

6. **API.** `AdminHealthResponse` gets `BlobStorageResponse Storage` as its last field:
   ```csharp
   public sealed record BlobStorageResponse(
     IReadOnlyList<BlobStorageServerResponse> Servers,
     long UploadedFiles, long UploadedBytes, long Conversions, long ConversionBytes);
   public sealed record BlobStorageServerResponse(
     string Address, string? Error, int ReadOnlyVolumes, IReadOnlyList<BlobStorageDiskResponse> Disks);
   public sealed record BlobStorageDiskResponse(
     string Directory, long UsedBytes, long AvailableBytes, double UsedPercent, string Level, bool HasErrors);
   ```
   - `Level` is `fine`, `warning` or `critical` (`HealthNames`). `UsedPercent` has one decimal.
   - The endpoint gets the thresholds from `IOptions<HealthOptions>`.
   - `CapacityResponse`'s summary drops "Blob storage space isn't reported (ADMIN-3)".
   - The route still needs `system.health`. Addresses and directories go to no other endpoint.

7. **Client.**
   - `Api/Health/`: `BlobStorageReport`, `BlobStorageServerInfo` and `BlobStorageDiskInfo`, mirroring the response. `HealthReport` gets `Storage`, and `IsComplete` checks its lists and strings.
   - `SystemHealthViewModel`, reset in `Clear()`:
     - `StorageRows` (`InfoRow`), one per disk: label "localhost:9327 · /data", value "7% used", detail "929 GB left". The detail adds " · disk errors" when it has them.
     - A server with an error is one row: label the address, value "unknown", detail the error.
     - `IsWarning` when the level isn't fine, the disk has errors, or the server has an error.
     - `StorageNote`: "This store doesn't report its free space." without servers; "3 volumes are read-only." when any are (summed over servers); otherwise `null`.
     - `StoredFilesText`: "1,204 uploaded files (3.2 GB) and 310 PDF conversions (1.1 GB)", with singular forms and invariant culture.

8. **Desktop.** In `CapacityCard`, below the existing grid, a second `Grid ColumnDefinitions="*,24,*"`:
   - left: label "BLOB STORAGE", `StorageRowList` (the `NodeRowList` template) and `StorageNoteText`;
   - right: label "STORED FILES", `StoredFilesText`, and the muted line "Thumbnails, previews and page PDFs are not counted."

   The write check needs no new control: it appears as a chip on the API's service row, like every check.

9. **Dev stack and tests' container.**
   - `docker-compose.yml`: add `-metricsPort=9327` to the SeaweedFS command and publish `9327:9327`. Update its comment.
   - `appsettings.Development.json` of the API: `"Storage": { "SeaweedFS": { "MetricsUrls": [ "http://localhost:9327/metrics" ] } }`.
   - `SeaweedFsFixture`: the same flag, a random published port, and a way to get its metrics URL.
   - `ScriniumApiFactory`: replace `IBlobStorageHealthReader` with a mock that returns an empty `BlobStorageHealth`. The factory runs in Development, so the real reader would call localhost.

10. **Docs.**
    - `docker/README.md`: the metrics address in the services table, the settings above, the versioned-bucket note (decision 3), that the metrics port must be reachable from the API but not from users, and that on Podman or Docker Desktop the numbers are the virtual machine's disk, not the Windows drive.
    - `docs/ARCHITECTURE.md` "Decisions (and why)": a row **"Blob storage health from SeaweedFS metrics and a write check"** with decisions 1, 3, 5, 7 and 8 and the reasons from the measurements.
    - `README.md`, "System health" bullet: mention storage space and the write check.
    - `PLAN.md`: move ADMIN-3 to `docs/HISTORY.md` and update **Current focus**. STOR-4: add that its job must leave keys under `health-check/` alone.

## Done when

- **Core** (`HealthProblemDetectorTests`, `HealthThresholdsTests`):
  - used share for a normal disk, `avail` 0 (100%) and 0 / 0 (0%);
  - levels at 84.9, 85, 94.9 and 95%, and with changed thresholds;
  - each new problem: present with the right severity, absent when healthy. Also: one space problem for a server with two bad disks; `LowSpaceVolumes` > 0 is critical at a fine level; read-only volumes alone give no problem;
  - a failed write check gives `storage-not-writable` and no `dependency-down`; with "Blob storage" down as well, only that one's `dependency-down`, and no `storage-metrics`;
  - a snapshot without `BlobStorage` gives no storage problem.
- **Infrastructure:**
  - `PrometheusTextTests`: labels, escapes (a Windows path), exponents, timestamps, `NaN`, comments, broken lines, empty text;
  - `SeaweedFsMetricsTests`: the sample above, two disks, several collections, missing fault metrics, no disk numbers;
  - `SeaweedFsMetricsReaderTests` (fake handler): one server down and one fine, 404, timeout, an oversized answer, order kept, no URL means no request;
  - `SeaweedFsOptionsTests`: every invalid setting, repeated URLs, none;
  - `BlobWriteProbeTests` (Moq, `FakeTimeProvider`): a success is reused until the interval ends; a failure is tried again at once and then recovers; a timeout; concurrent callers write once; the caller's cancellation is rethrown and not remembered; always the same key;
  - `ScriniumHealthChecksTests`: the write check has no ready tag; an interval of zero registers none; invalid thresholds and intervals stop startup;
  - `TimedCacheTests`: fresh, expired, shared read, failure not cached; `SystemHealthServiceTests`: the snapshot carries the reader's result.
- **`GetStoredFilesAsync`** over SQLite: originals and conversions apart, a failed file counted, an empty table.
- **API** (`HealthEndpointTests`): `storage` for an admin with levels as names; an unhealthy write check leaves `/health/ready` at 200.
- **Client and desktop:** `SystemHealthViewModelTests` for every row, note and text form above and for `Clear()`; an answer without `storage` is incomplete; a headless view test with a screenshot showing a fine disk, a warning disk and an unreadable server.
- **Container tests:** the reader against the real fixture gives one disk with `AvailableBytes` > 0, no errors and no `Error`; `BlobWriteProbe` succeeds with the app's limited keys, and fails against a bucket that doesn't exist; `GetStoredFilesAsync` on PostgreSQL.
- **UI live check:** `SystemHealthCheck` also expects a `StorageRows` row that isn't a warning, a non-empty `StoredFilesText`, a healthy "Blob storage writes" chip on the API's row, and no `storage-not-writable`, `storage-disk-error` or `storage-metrics` problem. Take a `system-health-capacity` screenshot with the card scrolled into view, and look at it. (`storage-space` is left out: a developer's disk may really be full.)
- The Definition of done in AGENTS.md passes, container tests included.

## Files

- New: `src/Scrinium.Core/Health/`, `src/Scrinium.Core/Interfaces/IBlobStorageHealthReader.cs`, `src/Scrinium.Infrastructure/Storage/SeaweedFS/`, `src/Scrinium.Infrastructure/Health/` (`BlobWriteProbe`, `TimedCache`, `Checks/BlobStorageWriteCheck`), the response and client records, and the tests above.
- Changed: the files under **What exists**, plus `HealthNames.cs`, `AdminHealthEndpoints.cs`, `Program.cs` and `appsettings.Development.json` of the API, `docker-compose.yml`, and the docs.
- Callers of the changed constructors: `HealthTestData.Report`, `MainWindowTests.Settings.cs` (`HealthReportOf`), `SystemHealthServiceTests`, and `ScriniumApiClientAdminTests` (JSON).

More than the usual 5 files: one feature from the store to the page, in one session as the user asked. ADMIN-4 also adds a field to `AdminHealthResponse` and `HealthReport` and a card to the same page, so don't build the two at the same time in one working tree.

## Out of scope

- Finding volume servers through the master, and volume slot numbers.
- Free space of other stores (MinIO, Ceph, NetApp). AWS S3 has no such limit.
- Refusing uploads when storage is nearly full.
- The size of renditions. Their sizes aren't recorded; listing the bucket would be slow and, on AWS, cost money.
- History, forecasts and charts (OPS-3), notifications (NOTIFY-1), and editing the thresholds in the app.
- Checking that stored blobs are intact, and removing orphaned ones (STOR-4).
- TLS client certificates or passwords for the metrics port. SeaweedFS serves it without a login, so it belongs on the internal network.

## Decided during build

_(filled in by the implementing session)_
