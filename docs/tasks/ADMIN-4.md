# ADMIN-4: Live search count and time on System status, and a search load generator

**PLAN item:** Backlog §1 "Features": ADMIN-4. **Status:** ready. Written 2026-12-23. The user's answers are in **Decisions already made**. One session, no slices.

**Goal:** An admin with `system.health` sees, on System status, how many searches people ran and how long they took, over the last 30 minutes, as soon as the page opens. The time is split into three layers: the whole API request, the OpenSearch round trip, and OpenSearch's own `took`. A slow database, a slow network or a slow cluster can each be told apart. The same measurements are published through .NET's built-in `System.Diagnostics.Metrics`, so OPS-3's exporter can collect them later without new code. A new `docker/search-load.ps1` sends realistic searches through the API for demos, using the same requests the desktop sends.

**What exists (read before writing code):**
- Search calls in the API:
  - `SearchEndpoints.SearchAsync` (`GET /api/search`): OpenSearch through `ISearchService.SearchSheetsAsync`, then PostgreSQL `IBundleReader.GetPageNumbersAsync` and `ListNameCache`.
  - `SearchEndpoints.GetFacetsAsync` (`GET /api/search/facets`).
  - `SimilarEndpoints.GetSimilarAsync` (`GET /api/bundles/{id}/similar`).
  - Each answers 403 without tokens, 400 for bad parameters, and the "Routed to me" short cuts answer 200 without asking OpenSearch.
- `OpenSearchSearchService`:
  - `SearchSheetsAsync`, `GetFacetsAsync` and `FindSimilarAsync` each `PostAsync(_indexPath + "_search")`, then `EnsureSuccessStatusCode`, read the body and parse it. No usable token returns an empty result without a call.
  - `SheetSearchResult.TookMs` and `SheetFacetResult.TookMs` already carry OpenSearch's `took`.
  - The typed client has the standard resilience pipeline (`AddScriniumResilience`, `HttpResilience.SearchSection`): retries and timeouts happen inside `PostAsync`.
  - The constructor is `(HttpClient, string indexName)`. It is built in `OpenSearchServiceCollectionExtensions.AddOpenSearch` (API and Worker), `OpenSearchSearchServiceTests`, and the container tests `DocumentIngestionTests`, `OpenSearchFacetsTests` (6 times) and `SearchIndexRebuildTests`.
- Health page API: `AdminHealthEndpoints` (`GET /api/admin/health`, `system.health`) returns `AdminHealthResponse` from `ISystemHealthService.GetSnapshotAsync`. `HeartbeatIdentity` (singleton: `InstanceId`, `Host`, `StartedAt`) is registered by `AddScriniumHealth` in every process. The response's `Instances` lists every process's heartbeat, with its service and state.
- Desktop page:
  - `SystemHealthViewModel` polls `GetHealthAsync` every `PollInterval` (5 s) while `IsShown`. It appends one `LivePoint` per poll for `LiveWindow` (30 min) and forgets them when hidden.
  - `SystemStatusView.axaml` has the `LiveCard` ("LAST 30 MINUTES", `LiveChart`), then `UploadsCard` and `StageTimesCard` side by side. `SystemStatusView.axaml.cs` redraws charts through `HealthCharts` (the only class that knows LiveCharts2) with `ChartColors.Of(this)` (Text, Grid, Accent, Success, Warning, Error).
  - `HealthCharts.Line` already draws a dot per point. `CountAxis`/`CountTop` keep an axis from collapsing on zero.
- Client DTOs: `Scrinium.Client/Api/Health/HealthReport.cs` and its siblings. `ScriniumApiClient.GetHealthAsync` checks the answer is complete.
- Tests to copy:
  - `HealthEndpointTests` (API);
  - `OpenSearchSearchServiceTests` (`RecordingHttpMessageHandler`);
  - `SystemHealthViewModelTests` and `MainWindowTests.Settings.cs` (`RailSettings_SystemHealth_OpensSystemStatusWithTheProblemsAndCharts`);
  - live check `SystemHealthCheck` (a second window as the dev admin through `session.Witness`).
- Load generator pieces:
  - `Scrinium.DocumentGenerator`: `Program.RunCommandAsync` (commands), `SeedOptions` (parsing, `DefaultApi`, `DefaultTokenUrl`, the duration format "90s, 10m, 1h");
  - `DevTokenProvider` / `ISeedTokenSource` / `DevCredential` / `SampleUploader` (User, Admin; tokens renewed before expiry);
  - `SampleVocabulary` (Marker, Topics, Services, Drugs, NeedleWords), `SampleCore.ExpectedSearches(count)`;
  - `docker/seed-sample-data.ps1` (API probe, tokens through `SCRINIUM_SEED_*` environment variables only, `-Raw` tokens from `get-dev-token.ps1`).
  - `Scrinium.Client.ScriniumApiClient(HttpClient, TimeProvider)` builds the desktop's exact search, facets and similar requests. `BearerTokenHandler` is the desktop's own.
  - `SearchViewModel.PageSize` (50) and `FacetOptions.Limit(false)` give the desktop's limits. The desktop asks for facets after the first page answers.

**Decisions already made (don't revisit):**
1. **Three layers are timed** (user, 2026-12-23; widens the PLAN item, which timed only OpenSearch).
   - **API request:** the whole endpoint, OpenSearch plus PostgreSQL and the caches, measured by an endpoint filter.
   - **OpenSearch round trip:** from before `PostAsync` to the end of reading the body. It doesn't include building or parsing JSON, and it includes the resilience pipeline's retries, because the user waited for them.
   - **Took:** OpenSearch's own `took`.

   The desktop-to-API trip stays out of scope, as the PLAN item says.
2. **What counts** (user, 2026-12-23):
   - Results pages (first page and load more) and "documents like this" are **Searches**. Facet requests are **Filter counts**, a separate line.
   - The metrics keep the three kinds apart (`search`, `similar`, `facets`); the page shows the two groups.
   - At the API layer:
     - 2xx is a success;
     - 5xx or an exception that isn't the client cancelling is a failure;
     - 4xx (no tokens, bad parameters, unknown bundle) isn't a search and isn't counted;
     - a request the client cancelled isn't counted.
   - At the OpenSearch layer:
     - a completed call is a success;
     - an HTTP error, `HttpRequestException`, a resilience timeout or unreadable JSON is a failure;
     - a cancelled call (the request's token) isn't counted;
     - no call (no usable token) isn't counted.
   - Failures are counted apart from successes and **left out of every average**: a timeout would drag the average up, and a refused connection would drag it down.
3. **Per instance, plus `System.Diagnostics.Metrics`** (user, 2026-12-23).
   - Each API process keeps its own window in memory: lost on restart, nothing stored, no migration.
   - The page names the instance that answered.
   - When more than one API instance is live, the page says so: "2 API instances are running; this shows only the one that answered (host)."
   - Summing replicas is OPS-3's job, through the meter below. No heartbeat summing.
4. **The server keeps the window, not the page.** Buckets of **10 s** over **30 minutes** (180 completed buckets), so opening the page shows the last 30 minutes at once. The page replaces the whole series on every poll; nothing is appended. The current, unfinished bucket is never returned (its last point would jump around).
5. **Totals, not averages, go over the wire.** Count, failed count, total milliseconds and total `took`, per bucket, per group, per layer. Averages are worked out only where shown, so any span (last minute, 30 minutes) averages correctly.
6. **It's a field on `GET /api/admin/health`** (`searches`), not a new endpoint. The page already polls it every 5 s; one request keeps the timestamps consistent. It isn't part of `HealthSnapshot`/`ISystemHealthService`: the status bar summary doesn't need it, and ADMIN-2 can read `SearchActivity` directly.
7. **No new health problem** (e.g. "searches are slow"). Thresholds for that would be a separate item if wanted. Don't add a PLAN item for it.
8. **Load generator: a .NET command with a PowerShell wrapper** (user, 2026-12-23).
   - `Scrinium.DocumentGenerator search-load` sends the desktop's own requests through `ScriniumApiClient`: `Scrinium.DocumentGenerator` gets a project reference to `Scrinium.Client` (no new package).
   - It reuses `DevTokenProvider` and the sample set's words, so queries find documents.
   - `docker/search-load.ps1` wraps it like `seed-sample-data.ps1`.
9. **No new packages.** `System.Diagnostics.Metrics` and `IMeterFactory` are part of .NET. Tests read instruments with the built-in `MeterListener`. They don't use `Microsoft.Extensions.Diagnostics.Testing`.
10. **Breaking changes are fine** (development phase): change constructors and DTOs freely.

**Changes:**

1. **Search activity** (`Scrinium.Core/Search/`, pure logic, no I/O).
   - New enums:
     - `SearchCallKind`: `Search`, `Similar`, `Facets`;
     - `SearchOutcome`: `Succeeded`, `Failed`.
   - New records:
     - `SearchLayerTotals(long Count, long Failed, double TotalMs)`: successes only in `Count`/`TotalMs`;
     - `SearchGroupTotals(SearchLayerTotals Requests, SearchLayerTotals OpenSearch, double TookTotalMs)`;
     - `SearchActivityBucket(DateTime Start, SearchGroupTotals Searches, SearchGroupTotals FilterCounts)`;
     - `SearchActivityWindow(DateTime ReadAt, TimeSpan BucketLength, IReadOnlyList<SearchActivityBucket> Buckets)`.
   - New `sealed class SearchActivity : IDisposable`, a singleton.
     - Constructor: `(TimeProvider timeProvider, IMeterFactory meterFactory)`.
     - `public static readonly TimeSpan BucketLength = TimeSpan.FromSeconds(10)`, `Window = TimeSpan.FromMinutes(30)`, `public const int BucketCount = 180`.
     - `void RecordRequest(SearchCallKind kind, SearchOutcome outcome, TimeSpan elapsed)`: API layer.
     - `void RecordOpenSearch(SearchCallKind kind, SearchOutcome outcome, TimeSpan elapsed, long? tookMs)`: OpenSearch layer. `tookMs` is added only on success; it is null on failure.
     - Throws `ArgumentOutOfRangeException` for an undefined enum or a negative elapsed.
     - `SearchActivityWindow Read()`: the 180 **completed** buckets ending at the start of the current bucket, oldest first, with zero totals where nothing happened.
     - Buckets are aligned to whole multiples of 10 s since the Unix epoch (UTC, `GetUtcNow` when the call ends).
     - Storage: a ring of 181 slots, keyed by bucket number, under one `lock`. A slot whose stored bucket number isn't the one wanted counts as empty, and is reset when written. If the clock goes back, a recording lands in the newest bucket seen rather than an old one.
     - `Search` and `Similar` go to `Searches`; `Facets` goes to `FilterCounts`.
     - The meter: `meterFactory.Create("Scrinium.Search")` with three `Histogram<double>`s, unit `s`. Each takes tags `scrinium.search.kind` (`search`/`similar`/`facets`) and `scrinium.search.outcome` (`succeeded`/`failed`):
       - `scrinium.search.request.duration`;
       - `scrinium.search.opensearch.duration`;
       - `scrinium.search.opensearch.took` (successes only, `took` ÷ 1000).
     - `Dispose` disposes the meter.
   - XML docs say what each layer means (decision 1) and that the window is per process (decision 3).

2. **OpenSearch layer** (`OpenSearchSearchService`).
   - Constructor: `(HttpClient httpClient, string indexName, SearchActivity activity, TimeProvider timeProvider)`, with `ThrowIfNull` on each.
   - One private helper sends a `_search` body and returns the body text plus the elapsed time:
     - start with `timeProvider.GetTimestamp()`, measure with `GetElapsedTime`;
     - `PostAsync`, `EnsureSuccessStatusCode`, `ReadAsStringAsync`.
   - Each of the three methods parses the text, then calls `RecordOpenSearch(kind, Succeeded, elapsed, result.TookMs)`.
   - On an exception from sending, reading or parsing (`catch (Exception) when (!ct.IsCancellationRequested)`), record `Failed` with the elapsed time so far and `null`, then `throw;`. A cancelled `ct` records nothing.
   - The no-token early returns record nothing.
   - `UpdateAsync` and the delete-by-query path are not measured: they are index writes, not searches.
   - `AddOpenSearch` registers `SearchActivity` with `TryAddSingleton`, built from `TimeProvider` (`sp.GetService<TimeProvider>() ?? TimeProvider.System`, as the initializer does) and `IMeterFactory`. It passes both to the typed client's factory, `(client, sp) => …`.
     - `WebApplicationBuilder` and `HostApplicationBuilder` already register `IMeterFactory`.
     - If a test resolves `AddOpenSearch` from a bare `ServiceCollection`, call `services.AddMetrics()` in `AddOpenSearch` if it compiles with Infrastructure's current references. If it doesn't, stop and ask: don't add `Microsoft.Extensions.Diagnostics` on your own.
   - Update every constructor call site listed in **What exists**. Container tests use `TimeProvider.System` and a `TestMeterFactory`.

3. **API layer** (`Scrinium.API`).
   - New `sealed class SearchActivityFilter(SearchCallKind kind) : IEndpointFilter`. It gets `SearchActivity` and `TimeProvider` from `context.HttpContext.RequestServices`, times `await next(context)`, and records by decision 2:
     - a result implementing `IStatusCodeHttpResult` uses its `StatusCode` (null means 200);
     - an exception records `Failed` and rethrows, unless `HttpContext.RequestAborted` is cancelled;
     - when `RequestAborted` is cancelled, it records nothing.
   - Add it with `.AddEndpointFilter(new SearchActivityFilter(...))` on the three endpoints: `/api/search` (Search), `/api/search/facets` (Facets), `/api/bundles/{id}/similar` (Similar).
   - `AdminHealthResponse` gets `SearchActivityResponse Searches`:
     ```csharp
     public sealed record SearchActivityResponse(
       string InstanceId, string Host, DateTime StartedAt, int BucketSeconds,
       IReadOnlyList<SearchActivityBucketResponse> Buckets);
     public sealed record SearchActivityBucketResponse(
       DateTime Start, SearchGroupTotalsResponse Searches, SearchGroupTotalsResponse FilterCounts);
     public sealed record SearchGroupTotalsResponse(
       long Count, long Failed, double TotalMs,
       long OpenSearchCount, long OpenSearchFailed, double OpenSearchTotalMs, double TookTotalMs);
     ```
     - Each record goes in its own file, with `From` mapping methods like the other responses.
     - `AdminHealthEndpoints.GetAsync` adds `SearchActivity` and `HeartbeatIdentity` parameters. `StartedAt` is the identity's, so the page can drop buckets from before this API process started.
     - JSON is camelCase like the rest. Times are UTC.

4. **Client** (`Scrinium.Client`).
   - `Api/Health/`: `SearchActivityReport`, `SearchActivityBucket`, `SearchGroupTotals`, mirroring the response. `HealthReport` gets `SearchActivityReport Searches`.
   - `GetHealthAsync`'s completeness check also requires `Searches` and `Searches.Buckets` to be non-null.
   - New pure class `Health/SearchActivitySummary` (static, tested directly).
     - Input: the report, the live API instance count, now and the time zone.
     - `Points`: one `SearchActivityPoint` per bucket that starts at or after the bucket holding `StartedAt`:
       ```csharp
       public sealed record SearchActivityPoint(
         DateTime LocalAt, double SearchesPerMinute, double FilterCountsPerMinute, double FailedPerMinute,
         double? RequestMs, double? OpenSearchMs, double? TookMs, double? FilterCountsMs);
       ```
       - Per-minute values are the bucket's count × 60 ÷ `BucketSeconds`.
       - `FailedPerMinute` counts API-layer failures of both groups.
       - Each average is that layer's `TotalMs ÷ Count` (`TookTotalMs ÷ OpenSearchCount`), or `null` when the count is 0, which draws a gap rather than a false 0.
     - `LastMinuteText`: over the last 6 buckets, "Last minute: 24 searches · 41 ms average".
     - `WindowText`: over every point, "Last 30 minutes: 612 searches · 47 ms average", plus " · 2 failed" when any failed.
       - Use "1 search" for one.
       - With no searches: "No searches in the last 30 minutes."
       - When fewer than 30 minutes have been kept (a recent restart), the span says so: "Since 14:02: …".
     - `BreakdownText`: "Of 47 ms in the API: OpenSearch round trip 31 ms, inside OpenSearch 25 ms", over the window, or `null` without searches.
     - `InstanceText`: "Counted by the API on host-1 since 14:02."
     - `ReplicaWarning`: decision 3's sentence when more than one API instance is live, else `null`.
     - Milliseconds are rounded to whole numbers, invariant culture.
   - `SystemHealthViewModel`:
     - `SearchPoints` (`IReadOnlyList<SearchActivityPoint>`, observable, replaced on every poll);
     - `SearchLastMinuteText`, `SearchWindowText`, `SearchBreakdownText`, `SearchInstanceText`, `SearchReplicaWarning` (and `HasSearchReplicaWarning`).
     - The live API count is the report's `Instances` with service `api` and a live state; use the same test `ServiceRowItem` uses for live.
     - `Clear()` resets them. Hiding the page doesn't need to keep anything: the next poll brings the whole window back.

5. **Desktop** (`Scrinium.Desktop`).
   - A new `SearchesCard` goes right after `LiveCard`:
     - header "SEARCHES (LAST 30 MINUTES)";
     - the muted lines `SearchWindowText`, `SearchLastMinuteText` and `SearchBreakdownText`;
     - `SearchReplicaWarning` in the warning style the page already uses, visible only when set;
     - then a `Grid ColumnDefinitions="*,14,*"` with `SearchCountChart` (sub-header "Per minute") and `SearchTimeChart` (sub-header "Average time");
     - then `SearchInstanceText`, small and muted;
     - accessible names on both charts.
   - `HealthCharts.ShowSearchCounts(chart, points, colors)`: lines "Searches" (Accent), "Filter counts" (Success) and "Failed" (Error), on a time X axis like `ShowLive` (`UnitWidth` 10 s), with a count axis from 0 whose labels allow decimals for per-minute values, keeping `CountTop`'s floor of 5.
   - `HealthCharts.ShowSearchTimes(chart, points, colors)`: lines "API request" (Accent), "OpenSearch round trip" (Warning), "Inside OpenSearch" (Text color, thinner), "Filter counts" (Success). The Y axis is milliseconds from 0 with a floor of 10, labels like "40 ms". Null values make gaps (`DateTimePoint` with a null value).
   - `SystemStatusView.axaml.cs` redraws both charts when `SearchPoints` changes and when the theme changes, as it does for the others.

6. **Load generator** (`Scrinium.DocumentGenerator`, new folder `Load/`).
   - `Scrinium.DocumentGenerator.csproj` gets a `ProjectReference` to `Scrinium.Client`, and `tests/Scrinium.DocumentGenerator.Tests` gets one too if its tests need the client types.
   - `SearchLoadOptions` (`sealed record`, `TryParse(args, out options, out error)` and `Usage`, shaped like `SeedOptions`):
     - `--duration <time>`: default `10m`, same format as `--stall-timeout`, at least `10s`;
     - `--rate <n>`: user searches per minute, default 60, 1–6000;
     - `--pattern steady|wave`: default `wave`;
     - `--max-in-flight <n>`: default 8, 1–100;
     - `--users user|admin|both`: default `both`;
     - `--seed <n>`: default 1;
     - `--api <url>`, `--token-url <url>`: defaults `SeedOptions.DefaultApi` / `DefaultTokenUrl`.
     - Unknown options, missing values and out-of-range numbers give an error (exit 2).
   - `SearchLoadPlan` (pure).
     - `double RateAt(TimeSpan elapsed)`: steady is `rate`; wave is `rate × (1 + 0.8 × sin(2π × elapsed ÷ 5 min))`, so the chart shows a visible wave between 0.2× and 1.8× the rate.
     - `long DueBy(TimeSpan elapsed)`: how many actions should have started by then, the integral of the rate, rounded down. The runner starts any due actions that aren't started yet, as long as fewer than `max-in-flight` are running. Actions it can't start in time are **skipped**, not queued, and counted as "behind", so a slow API isn't flooded.
   - `SearchQueryMix` (pure, `System.Random` seeded by `--seed`). `SearchAction Next()` returns:
     - **50%** a word from `SampleVocabulary.Topics`, `Services` or `Drugs`;
     - **20%** a query from `SampleCore.ExpectedSearches(SampleCore.Size)`;
     - **15%** two such words joined by a space;
     - **10%** `SampleVocabulary.Marker`;
     - **5%** an empty query sorted newest first.

     Each action also says whether it loads the next page (25%) and opens "documents like this" for the first hit (5%). The same seed gives the same sequence.
   - `SearchLoadRunner` (`sealed`).
     - Constructor: `(IReadOnlyList<IScriniumApiClient> clients, SearchLoadPlan plan, SearchQueryMix mix, TimeProvider time, TextWriter output)`. There is one client per dev user, and actions go round-robin across them.
     - One action does what the desktop does:
       1. `SearchAsync(query, SearchFilters.None, sort, 0, SearchViewModel.PageSize)`;
       2. when it answers, `GetSearchFacetsAsync(query, SearchFilters.None, FacetOptions.Limit(false), FacetOptions.Limit(false))`;
       3. then, if chosen and `Total > PageSize`, the next page at offset 50;
       4. then, if chosen and there is a hit, `GetSimilarAsync(firstHit.BundleId, IScriniumApiClient.SimilarLimit)`.
     - A `ScriniumApiException` counts that request as failed, and the action goes on to the next step where it can.
     - Each request is timed with `TimeProvider`.
     - Every 10 s it prints one line, for example `14:02:10  actions 98 · requests 241 · failed 0 · behind 0 · in flight 3 · 54 ms average (seen by this tool)`.
     - At the end it prints a summary with the same numbers for the whole run.
     - `RunAsync(TimeSpan duration, CancellationToken ct)` returns the exit code:
       - **0** when the run ended (or was cancelled with Ctrl+C) and at most 1% of requests failed;
       - **1** when more than 1% failed, or when the first request fails because the API isn't reachable (message: start the stack and the API).
     - On Ctrl+C it stops starting actions, waits up to 10 s for the running ones, prints the summary and returns as above. Ctrl+C is the normal way to end a demo.
     - Elapsed time and the 10 s ticks use `Task.Delay(…, time, ct)`, so tests drive it with `FakeTimeProvider`.
   - `Program`:
     - add `search-load [options]` to `Usage` and `RunCommandAsync`;
     - tokens come from the existing `SCRINIUM_SEED_USER_TOKEN` / `SCRINIUM_SEED_ADMIN_TOKEN` (and the refresh token variables), only those `--users` needs;
     - build an `IHttpClientFactory` with one named client per user, whose handler adds `Authorization: Bearer` from `DevTokenProvider` (a small `DelegatingHandler` in `Load/`: `DevTokenHandler(ISeedTokenSource, SampleUploader)`), base address `--api`;
     - wrap each in `ScriniumApiClient(client, TimeProvider.System)`;
     - wire Ctrl+C like `SeedAsync`.

7. **`docker/search-load.ps1`** (new; copy `seed-sample-data.ps1`'s structure and header style).
   - Parameters:
     - `-Duration '10m'`, `-Rate 60`, `-Pattern wave`, `-MaxInFlight 8`, `-Users both`, `-Seed 1`;
     - `-Api 'http://localhost:5233/'`.
   - Header comment:
     - what it does, and that it measures nothing itself: watch Admin → System status;
     - prerequisites: the stack, the API, the Worker, and some documents (`seed-sample-data.ps1`);
     - usage examples (`-Rate 300 -Pattern steady`, `-Duration 2m`);
     - exit codes 0/1/2.
   - It probes the API as the seed script does, gets `-Raw` tokens for the users needed, passes them through the environment only (restored afterwards, as the seed script does), and runs `dotnet run --project src\Scrinium.DocumentGenerator -- search-load …`. Its exit code is the tool's.
   - Mention it in `docker/README.md` beside the seed script (two lines).

8. **Docs.**
   - `docs/ARCHITECTURE.md` "Decisions (and why)": add a row **"Search activity measured in the API, in memory"** with decisions 1, 3 and 4 and the reason the OpenSearch node counters were rejected (per shard, query phase only, include rebuilds and admin reads; from the PLAN item). Built by ADMIN-4.
   - `PLAN.md`: move ADMIN-4 to `docs/HISTORY.md`, and update **Current focus**.

**Done when:**
- **Core** (`SearchActivityTests`, `FakeTimeProvider`, a `TestMeterFactory`, `MeterListener`):
  - a request and an OpenSearch call land in the right bucket and group;
  - Similar counts under Searches, Facets under Filter counts;
  - failures raise `Failed` and leave `Count`, `TotalMs` and `took` alone;
  - `Read` returns exactly 180 completed buckets, oldest first, never the current one, with zeros where nothing happened;
  - bucket edges: a call at exactly :10 goes to the new bucket;
  - after more than 30 minutes of silence, old values are gone (the ring is reused);
  - the clock going back adds to the newest bucket;
  - undefined kind or outcome, and a negative elapsed, throw;
  - the three histograms get the right values (seconds) and tags, and `took` only on success;
  - recording from many threads at once loses nothing (a `Parallel.For` of 10 000 calls sums correctly).
- **Infrastructure** (`OpenSearchSearchServiceTests`):
  - each of the three methods records a success with the round trip (the fake handler advances the `FakeTimeProvider`) and the parsed `took`;
  - a 500, an `HttpRequestException` and unreadable JSON each record a failure and still throw;
  - a cancelled token records nothing;
  - no usable token records nothing and sends nothing;
  - `UpdateAsync` records nothing;
  - the null-argument constructor tests cover the new parameters.
  - `AddOpenSearch` resolves `ISearchService` and one shared `SearchActivity`.
- **API** (`SearchActivityFilterTests`, plus `HealthEndpointTests`):
  - 200 records a success with the elapsed time;
  - a 500 result and a thrown exception record a failure (the exception is rethrown);
  - 400, 403 and 404 record nothing, and an aborted request records nothing;
  - the three endpoints carry the filter with the right kind (a request to each through `WebApplicationFactory`, with the search service faked, shows up in `Read()`);
  - `GET /api/admin/health` returns `searches` with the instance id, host, start time, 10 s buckets and 180 entries, and it still needs `system.health`.
- **Client:**
  - `SearchActivitySummaryTests`:
    - per-minute values and averages;
    - `null` averages for empty buckets;
    - buckets before `StartedAt` dropped, and the "Since 14:02" text after a restart;
    - the singular, plural and failed texts, and "No searches…";
    - the breakdown;
    - the replica warning only with 2 or more live API instances;
    - stopped or silent API instances don't count.
  - `SystemHealthViewModelTests`: a poll replaces `SearchPoints` (not appended) and fills the texts; `Clear` empties them.
  - `ScriniumApiClientAdminTests`: a health answer without `searches` is unreadable.
- **Desktop** (`MainWindowTests.Settings.cs`, real clicks):
  - opening System status with a report holding searches shows `SearchesCard`, both charts with their series (names and point counts) and the texts;
  - a report with two live API instances shows the warning;
  - screenshots of the card in light and dark (`ViewCapture.SavePng`).
- **Load generator** (`tests/Scrinium.DocumentGenerator.Tests`):
  - `SearchLoadOptionsTests`: the defaults, every option, and each error;
  - `SearchLoadPlanTests`: steady `DueBy` over a minute; wave `RateAt` at 0, 75 s, 150 s and 225 s, and `DueBy` over a whole period equals rate × 5;
  - `SearchQueryMixTests`: the same seed gives the same 1000 actions; every kind appears with roughly its share (±5% over 10 000); queries come only from the named lists;
  - `SearchLoadRunnerTests` (Moq `IScriniumApiClient`, `FakeTimeProvider`):
    - one action calls search then facets in that order with the desktop's limits;
    - load more and similar happen only when chosen and possible;
    - `max-in-flight` holds, with actions skipped and counted as behind;
    - failures are counted, and the exit code is 1 above 1%;
    - an unreachable API at the first request gives 1;
    - cancellation prints the summary and gives 0;
    - the 10 s progress line is printed.
- **Live check:** a new `-Only search-activity` check (`SearchActivityCheck`, registered in `Program.Checks`):
  1. as the window's user, it runs 3 searches with real typing and Enter in the search box, and calls `GetSimilarAsync` once through `session.ApiClient`;
  2. then the admin window (as in `SystemHealthCheck`) opens Settings → System status;
  3. it waits up to 30 s (a bucket must finish and a poll must come) until the window's search count has grown by at least 4 since the check started (read the numbers through the view model's report, not by parsing text);
  4. it checks that `SearchesCard`'s charts have points and that `SearchWindowText` isn't "No searches…";
  5. it saves `search-activity`.

  The agent runs the whole live check and looks at every screenshot.
- **Load script, by hand:** with the stack, the API, the Worker and the processing worker running and some documents loaded, run `.\docker\search-load.ps1 -Duration 2m -Rate 120`. Watch its progress lines show no failures, and watch System status show the wave in the count chart. Note the final summary line in the task's reply.
- The definition of done in AGENTS.md passes, **including `.\docker\container-tests.ps1`**: `OpenSearchSearchService` and three container test files change.
- Linux: no Windows-only code. The script is PowerShell 7, like the others.
- `PLAN.md` and `docs/ARCHITECTURE.md` are updated as in change 8.

**Files:**
- Core:
  - `Search/`: new `SearchCallKind`, `SearchOutcome`, `SearchLayerTotals`, `SearchGroupTotals`, `SearchActivityBucket`, `SearchActivityWindow`, `SearchActivity`.
- Infrastructure: `Search/OpenSearch/OpenSearchSearchService.cs`, `OpenSearchServiceCollectionExtensions.cs`.
- API:
  - `Endpoints/`: new `SearchActivityFilter`, `SearchActivityResponse`, `SearchActivityBucketResponse`, `SearchGroupTotalsResponse`;
  - `AdminHealthResponse.cs`, `AdminHealthEndpoints.cs`, `SearchEndpoints.cs`, `SimilarEndpoints.cs`.
- Client:
  - `Api/Health/`: new `SearchActivityReport`, `SearchActivityBucket`, `SearchGroupTotals`, and `HealthReport.cs`;
  - `Health/`: new `SearchActivitySummary`, `SearchActivityPoint`;
  - `ViewModels/SystemHealthViewModel.cs`, `ScriniumApiClient.cs`.
- Desktop: `Views/Settings/SystemStatusView.axaml(.cs)`, `HealthCharts.cs`.
- LiveCheck: new `Checks/SearchActivityCheck.cs`, plus `Program.cs`.
- DocumentGenerator:
  - `Load/`: new `SearchLoadOptions`, `SearchLoadPlan`, `SearchQueryMix`, `SearchAction`, `SearchLoadRunner`, `DevTokenHandler`;
  - `Program.cs`, `.csproj`.
- Scripts: new `docker/search-load.ps1`, and `docker/README.md`.
- Tests: those named in **Done when**, plus the container tests' constructor calls and a `TestMeterFactory` in each test project that needs one.
- Docs: `docs/ARCHITECTURE.md`, `PLAN.md`, `docs/HISTORY.md`.

More than 5 files: one feature across the API, client, desktop, live check and the load tool, in one session as the user asked.

**Out of scope:**
- The desktop-to-API trip and client-reported timings.
- Summing several API replicas on the page (OPS-3 collects the meter), and any exporter or OpenTelemetry package (OPS-3).
- History beyond 30 minutes, anything stored, and percentiles on the page (the meter's histograms allow them later).
- A "searches are slow" health problem, thresholds or alerts.
- Timing index writes, rebuilds or admin reads.
- The diagnostics report (ADMIN-2), which may read `SearchActivity` later.
- Load for uploads, or filters other than the empty-query sort in the load generator.
- No new packages.