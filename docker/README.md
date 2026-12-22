# Local dev stack (Podman or Docker)

Everything Scrinium needs to run locally, in containers. The API, the Worker and the processing worker run on your machine with `dotnet run` (or your IDE) and talk to these services.

## Quick start

```powershell
.\docker\up.ps1      # start everything and wait until it is healthy
.\docker\down.ps1    # stop (data is kept)
```

`up.ps1` does all the setup:

1. Creates `.env` from `.env.example` on first run (dev-only defaults; `.env` is gitignored).
2. Starts the containers and waits for every health check.
3. Applies the EF Core migrations the database doesn't have yet (`dotnet dotnet-ef database update`; nothing on an up-to-date database). This builds the API first, so stop the API and both workers before running `up.ps1`, or skip this with `-SkipMigrations`.
4. Stores the dev connection string in the API, Worker and processing worker (`src\Scrinium.Processing`) **user-secrets** (outside the repo). Skip this with `-SkipUserSecrets`.
5. Prints the URLs below.

Keycloak imports the dev realm by itself on its first start, so after `.\docker\down.ps1 -Volumes` one `up.ps1` brings back the users, the clients and the database schema. The data (documents, the search index) stays empty.

Podman is used when installed, otherwise Docker. On Windows/macOS, if Podman can't connect: `podman machine start`.

## Services

| Service | URL (from your machine) | From other containers | Credentials (`.env`) |
|---|---|---|---|
| pgAdmin | http://localhost:5050 | – | No login (desktop mode). Server **Scrinium (dev)** is preconfigured and connects without a password prompt. |
| PostgreSQL | `localhost:5432` | `postgres:5432` | `scrinium` / `scrinium-dev-only`. Databases: `scrinium` (app), `keycloak`. |
| Solr | http://localhost:8983/solr/ | `http://solr:8983/solr/` | none. Core `scrinium`. |
| SeaweedFS filer | http://localhost:8888/ | `http://seaweedfs:8888/` | none. Master UI: http://localhost:9333 |
| Gotenberg | http://localhost:3000/ | `http://gotenberg:3000/` | none. Converts Office and text files to PDF (CONV-1); only the processing worker calls it. |
| Tika | http://localhost:9998/ | `http://tika:9998/` | none. Reads file metadata and PDF page text (ING-5) and OCRs pages through its `ocr` preset (ING-3); only the processing worker calls it. |
| Keycloak | http://localhost:8180/admin | `http://keycloak:8080` | `admin` / `scrinium-dev-only` |
| OpenSearch (profile `opensearch`, not started by `up.ps1`) | http://localhost:9200/ | `http://opensearch:9200/` | none: the security plugin is off. SEARCH-12 spike only; see [OpenSearch](#opensearch-search-12-spike). |

App settings already match: `Search:Solr:BaseUrl` = `http://localhost:8983/solr/scrinium/`, `Storage:SeaweedFS:BaseUrl` = `http://localhost:8888/`, `Conversion:Gotenberg:BaseUrl` = `http://localhost:3000/` and `Extraction:Tika:BaseUrl` = `http://localhost:9998/` (processing worker).

Connection string (set in user-secrets by `up.ps1`):

```
Host=localhost;Port=5432;Database=scrinium;Username=scrinium;Password=scrinium-dev-only
```

For the DocumentGenerator console, set it as an environment variable instead:

```powershell
$env:ConnectionStrings__DefaultConnection = 'Host=localhost;Port=5432;Database=scrinium;Username=scrinium;Password=scrinium-dev-only'
```

## Keycloak (realm `scrinium`)

Imported from [`keycloak/import/scrinium-realm.json`](keycloak/import/scrinium-realm.json) on first start.

| | |
|---|---|
| OIDC authority (API on your machine) | `http://localhost:8180/realms/scrinium` |
| API audience | `scrinium-api` |
| Dev users | `devuser` / `devpass` (roles `user`, `document:read`, `document:write`; group `engineering`)<br>`devadmin` / `devpass` (adds `admin`, `document:delete`; group `finance`) |
| Clients | `scrinium-api` (bearer-only resource), `scrinium-dev` (public, password grant for scripts), `scrinium-desktop` (public, Authorization Code + PKCE; the desktop client signs in with it in an in-app web dialog, redirect `http://127.0.0.1/signin-callback`) |

Access tokens carry the claims the API turns into Scrinium access tokens (`AccessTokens.FromClaims`):

| Claim | Example | Scrinium token |
|---|---|---|
| `sub` | `c3756dd4-…` | `user_c3756dd4-…` |
| `role` (realm roles) | `user`, `document:read` | `role_user`, `role_document:read` |
| `department` (groups) | `engineering` | `dept_engineering` |

Get a token:

```powershell
.\docker\get-dev-token.ps1                    # devuser; prints the token and its claims
.\docker\get-dev-token.ps1 -User devadmin
$token = .\docker\get-dev-token.ps1 -Quiet    # token only
$response = .\docker\get-dev-token.ps1 -Raw  # whole response, incl. refresh_token (used by ui-live-check.ps1)
```

The issuer (`iss`) is the URL used to request the token: `http://localhost:8180/...` from your machine, `http://keycloak:8080/...` from inside the container network.

**Session lifetimes** (set in the realm file): access tokens last 1 hour (`accessTokenLifespan`), and a session ends after 2 hours without a token renewal (`ssoSessionIdleTimeout`) or after 10 hours in any case (`ssoSessionMaxLifespan`). The desktop client renews its access token with the refresh token before it expires (UI-6), and "Sign out" revokes the refresh token, which ends the session (Keycloak admin console: realm `scrinium` > Sessions). A realm imported before these settings existed falls back to Keycloak's default 30-minute idle timeout, shorter than the token, and renewal then fails: re-import it as described below.

**Changed the realm file?** Keycloak only imports a realm that doesn't exist yet. Either wipe everything with `.\docker\down.ps1 -Volumes`, or delete just the realm and restart Keycloak:

```powershell
podman exec scrinium-keycloak /opt/keycloak/bin/kcadm.sh config credentials --server http://localhost:8080 --realm master --user admin --password scrinium-dev-only
podman exec scrinium-keycloak /opt/keycloak/bin/kcadm.sh delete realms/scrinium
podman compose restart keycloak
```

## End-to-end smoke test

Checks the whole path: upload through the API (202 Accepted), the processing worker, outbox, Worker, Solr index and its access filter.

```powershell
.\docker\up.ps1                                                # also applies the migrations
dotnet run --project src\Scrinium.API --launch-profile http   # terminal 2
dotnet run --project src\Scrinium.Worker                       # terminal 3
dotnet run --project src\Scrinium.Processing                   # terminal 4
.\docker\e2e-smoke.ps1                                         # -User devadmin, -ApiUrl, -TimeoutSeconds
.\docker\ui-live-check.ps1                                     # the desktop window against the API; -Only <check>, -Output <dir>
```

It uploads a unique PDF as `devuser` (so de-duplication never reuses an earlier file), polls `GET /api/documents/uploads/{jobId}` until the processing worker reports `Ready`, waits for the Worker, then checks that Solr returns every sheet of the new bundle for the user's tokens and none for an unrelated token, and that the outbox has no unprocessed messages. Exit code 0 means every check passed.

## Rebuilding the search index

Empties the Solr core, brings its schema to exactly what the code requires (adds missing fields and field types, replaces those whose definition changed, deletes retired fields such as `name` and the schemaless copy-field directives of the sheet fields), and queues a `SheetIndexed` outbox message for every sheet. Use it when the Worker stops with "fields with the wrong definition", after a change to `SolrSchema` that needs it, or whenever Solr and PostgreSQL disagree.

```powershell
# Stop the normal Worker first: the command doesn't coordinate with it.
dotnet run --project src/Scrinium.Worker -- rebuild-search-index
# -> "Rebuild queued <n> sheets. Start the Worker to index them." (exit code 0; 1 and a message on stderr on failure)
dotnet run --project src/Scrinium.Worker
```

Search returns incomplete results until the Worker has worked through the queue. The rebuild re-indexes from PostgreSQL; it doesn't re-extract file metadata.

## Worker and outbox

The Worker reads the outbox event log: every event (`OutboxMessages`) has one delivery (`OutboxDeliveries`) per consumer, and the Worker claims deliveries in batches with a lease. It wakes on a PostgreSQL notification (channel `scrinium_outbox`, sent by an insert trigger), so an upload is usually searchable within a second or two. If that connection drops (e.g. Postgres restarts), the Worker logs a warning, polls every `PollInterval` and logs "Reconnected" once it listens again.

Settings (section `Outbox`; set them in `appsettings.json`, user-secrets, environment variables such as `Outbox__BatchSize=10`, or on the command line):

| Setting | Default | What it does |
|---|---|---|
| `Outbox:BatchSize` | `100` | Most deliveries one consumer claims at once. After a full batch the Worker goes again at once. |
| `Outbox:LeaseDuration` | `00:02:00` | How long a claim is held. A Worker that dies leaves its claims until they run out; then another Worker takes them. |
| `Outbox:PollInterval` | `00:00:05` | Longest wait between batches when no notification arrives. |
| `Outbox:Retention` | `7.00:00:00` | Fully processed events older than this are deleted (checked once an hour). |

**Several Workers** can run at once against the same database; each delivery is processed by one of them:

```powershell
dotnet run --project src/Scrinium.Worker --no-build                            # terminal 1
dotnet run --project src/Scrinium.Worker --no-build -- --Outbox:BatchSize=10   # terminal 2
```

Several Workers can run side by side: the indexer's advisory locks (ARCH-2c) keep one from writing a sheet's older state over a newer one in Solr. `rebuild-search-index` still repairs an index that drifted for any other reason.

**Dead letters:** a delivery that failed 5 times is no longer retried. The Worker logs an error when that happens, and a warning with the count at every hourly retention run. List them with:

```powershell
podman exec scrinium-postgres psql -U scrinium -d scrinium -c "select * from outbox_dead_letters"
```

There is no retry command yet; after fixing the cause, `rebuild-search-index` re-indexes everything.

## Processing worker and ingestion jobs

An upload (ARCH-3) stores the file and answers `202 Accepted` with a `jobId`; the sheets come later. `src/Scrinium.Processing` claims the `IngestionJobs` rows with a lease (`FOR UPDATE SKIP LOCKED`, like the outbox) and runs each through its stages: **Split** (page images and page count), **Extract** (file metadata and page text, from Tika), **Attach** (sheets added to the bundle, `SheetIndexed` events written), then **Done**. `GET /api/documents/uploads/{jobId}` reports `Processing`, `Ready` or `Failed`. It wakes on a PostgreSQL notification (channel `scrinium_ingestion`, sent by a trigger when a job is added or rescheduled) and otherwise polls every `PollInterval`.

A stage that throws is retried after 10 s, 20 s, 40 s… (at most 5 minutes) until `MaxAttempts`; then the job is `Failed`. A file that can't be read (no pages, missing blob) fails at once. When the only upload into a new document fails, that empty document is deleted.

Settings (section `Processing`):

| Setting | Default | What it does |
|---|---|---|
| `Processing:Concurrency` | `1` | Jobs one processing worker runs at the same time. |
| `Processing:LeaseDuration` | `00:10:00` | How long a claim is held. A worker that dies leaves its jobs until the lease runs out; then another takes them. |
| `Processing:PollInterval` | `00:00:05` | Longest wait between claims when no notification arrives. |
| `Processing:MaxAttempts` | `5` | Attempts before a job is `Failed`. |

Calls to SeaweedFS and Solr from the API, the Worker and the processing worker are retried 3 times with backoff on network errors, timeouts and 5xx (ARCH-3c), with a per-attempt and per-call timeout (Solr 10 s / 30 s, blobs 60 s / 120 s). Change them under `Http:Resilience:Search` and `Http:Resilience:Storage`, e.g. `Http__Resilience__Search__AttemptTimeout__Timeout=00:00:20`.

Several processing workers can run against the same database. See the queue with:

```powershell
podman exec scrinium-postgres psql -U scrinium -d scrinium -c "select * from ingestion_queue"
```

## Gotenberg (document conversion)

`gotenberg/gotenberg:8.40.0` (pinned; `ContainerImages.Gotenberg` must equal it) converts DOC, DOCX, RTF, ODT, TXT, XLS, XLSX, ODS, PPT, PPTX and ODP files to PDF through LibreOffice (CONV-1). The processing worker's `GotenbergDocumentConverter` posts to `forms/libreoffice/convert`; the API and the Worker never call it. Check it with `curl http://localhost:3000/health`. Uploads of these formats are not accepted yet (CONV-1c).

Flags in `docker-compose.yml`:

| Flag | Why |
|---|---|
| `--api-timeout=120s` | Gotenberg's own limit per request. The client's timeout (`Http:Resilience:Conversion`, 150 s) is longer, so Gotenberg answers first. |
| `--webhook-disable=true` | Gotenberg must never call a URL given in a request. |
| `--chromium-disable-routes=true` | The HTML, Markdown and URL routes are out of scope, and HTML can fetch remote resources. |
| `--libreoffice-restart-after=10` | The default, written down: restart LibreOffice after 10 conversions. |

What Gotenberg answers for each kind of file (measured, not guessed) is in `docs/benchmarks/CONV-1.md`: a password-protected DOCX, XLSX or ODT is a 400 whose text says `password-protected`; a damaged file, and a password-protected legacy DOC or XLS, are a 500 that the processing worker retries. The dev stack has outbound network access, so a document that links a remote image may make LibreOffice fetch it; a deployment must not allow that (OPS item in `PLAN.md`).

## Tika (extraction)

`apache/tika:4.3.0-full` (pinned, Tika 4.3.0 since OPS-6; `ContainerImages.Tika` must equal it) reads each upload's metadata and the text layer of each PDF page (ING-5). The processing worker's `TikaExtractor` calls `PUT meta` (metadata as JSON) and `PUT tika/xml` (page text as XHTML); the API and the Worker never call it. Check it with `curl http://localhost:9998/version`. The Extract stage calls both for every new file (page text only when the file whose pages became sheets is a PDF). Uploads made before ING-5b kept mock metadata; reset the stack (`down.ps1 -Volumes`) to drop them.

The `-full` image carries Tesseract 5.5.0 and the `deu eng fra ita jpn osd spa` language packs. Tika 4.x reads no per-request headers for OCR or attachments (the 3.x `X-Tika-OCRskipOcr` and `X-Tika-Skip-Embedded` are ignored), so the server config turns OCR off and skips attachments for every request, and turns OCR on only in the named preset `ocr` (ING-3). The processing worker's `TikaOcr` calls `PUT tika/preset/ocr/xml` with one page as a one-page PDF and gets that page's OCR text as XHTML; a client can pick the preset by name but can't send parser settings (`allowPerRequestConfig` is off, so `/tika/config/*` answers 403). Try it with `curl -T page.pdf -H "Content-Type: application/pdf" -H "Accept: text/xml" http://localhost:9998/tika/preset/ocr/xml`.

Settings are in `docker/tika/tika-config.json` (Tika 4.x reads only JSON), mounted read-only at `/tika-config.json` (the container tests copy in the same file; `TikaConfigTests` checks its values):

| Setting | Why |
|---|---|
| `parse-context.timeout-limits.totalTaskTimeoutMillis` 60000 | Tika stops a parse after 60 s and answers 503. It parses in forked child processes, so a hang or an out-of-memory restarts a child, not the server. The client's timeout (`Http:Resilience:Extraction`, 90 s) is longer, so Tika gives up first. |
| `pipes.forkedJvmArgs` `-Xmx1g` | Each child's heap. Tika 4.x starts several children (4 on the 32-core dev machine, sized by core count), so allow about 1 GB per child plus the server. |
| `parse-context.text-recognizers.enabled` `false` | No OCR on `meta` and `tika/xml`: a text PDF never waits for Tesseract. |
| `parse-context.skip-embedded-document-selector` | Attachments in a file add no text, pages or metadata. |
| `server.endpoints` `meta`, `tika`, `version` | Only the routes the processing worker calls, plus `/version` for the health check. Every other route answers 404. The preset routes (`tika/preset/<name>/…`) belong to `tika`; an unknown preset is a 404. |
| `presets.ocr` | Laid over `parse-context` (so the 60 s limit and the skipped attachments still apply): `text-recognizers.enabled` `true`; `pages.text` `OCR` (render every page and read it with Tesseract, ignoring any text layer; the processing worker sends only pages that need it); `pages.render.dpi` 300; `tesseract-ocr-parser.language` `eng+deu`. Measured in `docs/benchmarks/ING-3.md`: 0.4–2 s per page, about 20% more for `deu` than `eng` alone. Pages turned 90° or 180° are read without any setting (Tesseract's default page segmentation detects the orientation). Tesseract uses several cores per page; 4 children OCRing at once ran at almost full speed on the 32-core dev machine. |

What Tika answers for each kind of file (measured, not guessed) is in `docs/benchmarks/ING-5.md` ("Re-run on Tika 4.3.0"): for a PDF that needs a password or an empty file, `tika/xml` answers 422 and `meta` answers 200 with a `tk:exception:container-exception` key; either way the file is stored without metadata or text. Tika 4.x picks its parser from the bytes, so bytes that aren't the declared type are parsed as what they are; `TikaExtractor` keeps page texts only when Tika read a PDF. (The client sends the type the API checked, so this doesn't happen in the pipeline.) A truncated PDF is a 200 with the pages Tika could recover. When a parse times out, Tika answers 503; the processing worker's stage retries it. The dev stack has outbound network access; a deployment should give Tika none (OPS item in `PLAN.md`).

## OpenSearch (SEARCH-12 spike)

The `opensearch` service exists for the SEARCH-12 spike (`src/Scrinium.Infrastructure/Search/OpenSearch/`): the API and Worker still search with Solr, so nothing needs it. It sits behind a compose profile, so `up.ps1` and `down.ps1` leave it alone. Start and stop it by hand:

```powershell
podman compose --profile opensearch up -d opensearch    # http://localhost:9200/
podman compose --profile opensearch stop opensearch
```

- **`vm.max_map_count`:** OpenSearch refuses to start below 262144. On Windows the setting belongs to the Podman machine, not to Windows. Check it with `podman machine ssh "sysctl vm.max_map_count"` (this machine had 1048576 on 2026-12-21). If it is lower, set it until the next restart with `podman machine ssh "sudo sysctl -w vm.max_map_count=262144"`. To keep it, add `vm.max_map_count=262144` to `/etc/sysctl.d/99-opensearch.conf` inside the machine.
- **Security plugin off (dev only):** `DISABLE_SECURITY_PLUGIN=true` and `DISABLE_INSTALL_DEMO_CONFIG=true` run the single local node over plain HTTP without a login. Otherwise OpenSearch 2.12+ needs `OPENSEARCH_INITIAL_ADMIN_PASSWORD` and TLS. Never run a shared or reachable node like this. SEC-4 covers TLS.
- **Heap:** 1 GiB in compose (`OPENSEARCH_JAVA_OPTS`), 512 MiB in the container tests.
- **Data:** volume `scrinium_opensearch-data`. `down.ps1 -Volumes` only removes it when the profile is active (`podman compose --profile opensearch down -v`).

## Container tests

`tests/Scrinium.Containers.Tests` (TEST-2) tests the code only real services can check: the outbox claim (`FOR UPDATE SKIP LOCKED`), the `NOTIFY` trigger and listener, the dead-letter view, retention, the document number sequence and the EF migrations on PostgreSQL; schema setup, indexing, ACL-filtered search, highlighting, deletes and the reset on Solr; blob round trips on SeaweedFS; conversions of Office and text files to PDF on Gotenberg; metadata and page text on Tika; the SEARCH-12 OpenSearch prototype (strict mapping, bulk failures, search cases, the `cardinality` count's error). The tests start their own containers with [Testcontainers](https://dotnet.testcontainers.org/), one per service per run, on random ports, so they run whether the dev stack is up or not and never touch its data.

```powershell
.\docker\container-tests.ps1                          # all of them (about a minute with a warm build)
.\docker\container-tests.ps1 -Filter OutboxClaimTests # one class (FullyQualifiedName~ when there is no operator)
.\docker\container-tests.ps1 -TimeoutMinutes 30       # time limit for the whole run (default 15)
```

- **Off by default.** The tests run only when `SCRINIUM_CONTAINER_TESTS=1`. A plain `dotnet test` reports them as *skipped* and starts no container; that skipped count is expected. With the variable set, a missing or broken runtime **fails** the tests, never skips them.
- **What the script does:** finds the Docker-compatible endpoint and sets `DOCKER_HOST` (on Windows `npipe://./pipe/podman-machine-default`, from `podman machine inspect`; an existing `DOCKER_HOST` wins), sets `TESTCONTAINERS_RYUK_DISABLED=true` with Podman (rootless Podman can't give the Ryuk cleanup container the socket mount it needs), sets the variable and a session id, pulls missing images, runs `dotnet test` on the project and kills it after the time limit (a hung xUnit v3 test isn't stopped by `--blame-hang-timeout`, ISSUE-10). Every container carries the label `scrinium.tests.session=<id>`; with Ryuk off the fixtures remove their containers, and the script then removes any still labelled with its session id, only those. Exit codes: 0 passed, 1 a test failed, the run timed out or the runtime is unreachable, 2 bad arguments.
- **Images** are the dev stack's, held in `ContainerImages` and checked against `docker-compose.yml` by `ContainerImagesTests` (a plain test). Change both together.
- **Isolation:** each PostgreSQL test class gets its own database with the real migrations applied; each Solr test class gets its own core (a copy of Solr's `_default` configset, so managed schemas don't mix; the container runs standalone with `solr-precreate`, like the dev stack); each OpenSearch test class gets its own index names on one single-node container (security off, like the compose service); SeaweedFS tests use their own keys.
- **Running them by hand** (e.g. from an IDE): set `DOCKER_HOST`, `TESTCONTAINERS_RYUK_DISABLED=true` and `SCRINIUM_CONTAINER_TESTS=1`, then `dotnet test tests/Scrinium.Containers.Tests`. Containers of a run you kill are left behind: `podman ps -a --filter label=scrinium.tests.session` lists them.

## Search benchmark

`search-benchmark.ps1` (SEARCH-7) measures the ways of filtering search results by ACL on one core with about 10M synthetic sheets, and writes `docs/benchmarks/SEARCH-7.md`. It runs `src/Scrinium.SearchBenchmark` against its own container, `scrinium-bench-solr`: the dev stack's Solr image, core `scrinium-bench`, host port **8984**, volume `scrinium-bench-solr`. It never touches `scrinium-solr` or its data, and works whether the dev stack is up or not.

```powershell
.\docker\search-benchmark.ps1                          # generate 10M sheets, then measure (hours)
.\docker\search-benchmark.ps1 -Phase generate          # load the data only (the index survives between runs)
.\docker\search-benchmark.ps1 -Phase run               # measure the loaded core and rewrite the report
.\docker\search-benchmark.ps1 -Sheets 200000           # a smaller size; -Phase run needs the same -Sheets and -Seed
.\docker\search-benchmark.ps1 -Heap 6g                 # Solr heap (default 4g); recreates the container, keeps the volume
.\docker\search-benchmark.ps1 -Phase run -- --requests 10 --variants AE   # more tool options after --
.\docker\search-benchmark.ps1 -Remove                  # delete the container and its volume, nothing else
.\docker\search-benchmark.ps1 -Engine opensearch -Sheets 1000000 -Heap 2g   # SEARCH-12b: OpenSearch, variant C
.\docker\search-benchmark.ps1 -Report docs\benchmarks\x.md -- --title "My run"  # another report file and title
```

- **OpenSearch (SEARCH-12b):** `-Engine opensearch` uses its own container, `scrinium-bench-opensearch`: the compose OpenSearch image, single node, security off, index `scrinium-bench` with one primary shard and no replicas, host port **9201**, volume `scrinium-bench-opensearch`. It runs variant C only, with the production request (`OpenSearchSearchService.BuildSearchBody`) and the bundle count from `cardinality`, so a checked count may be off by up to 1% (the report gives the largest error). The default report is `docs/benchmarks/SEARCH-12-opensearch.md`. `-Heap` sets `-Xms`/`-Xmx`. **Each engine runs alone:** the script stops the other engine's benchmark container before it starts (the data stays). `-Remove` deletes only the chosen engine's container and volume.

- **Variants**, all in one core (every document carries every variant's fields, so text, scoring and layout are the same): A join to the bundle document (today), B container ids plus override tokens, C tokens copied onto every sheet, D join to a container document, E C with each group token a separately cached `filter(...)` clause, F B with each container a separately cached clause.
- **Correctness:** every empty search's hit count must equal the generator's count of bundles the user may see; a mismatch stops the run with exit code 1. `SearchBenchmarkTests` (container tests) checks the same on 5,000 sheets bundle by bundle.
- **Comparing runs:** every run ends by measuring ACL changes, which re-index up to 1.6M sheets, so the next run on the same index sees deleted documents and other segments (back-to-back runs got 20–30% slower, SEARCH-9). To compare two versions of a query, run `-Phase generate` before each measured run (about 5 minutes for 10M sheets).
- **Memory:** on Windows the Podman machine runs in WSL, which gets half the host's memory by default; `podman machine list` shows a `MEMORY` value that WSL ignores, and `podman machine set --memory` is refused for WSL machines. `podman machine ssh free -m` shows what the machine really has. To change it, set `memory=` under `[wsl2]` in `%UserProfile%\.wslconfig` and run `wsl --shutdown`.
- **The report** keeps everything after its "End of the generated part" line, so the hand-written summary survives a new run.
- **Other data shapes:** the tool takes `--mean-bundle-size`, `--containers`, `--users`, `--departments`, `--roles`, `--wide-roles`, `--override-share`, `--words-per-page` and `--vocabulary` (see `--help` output on a bad argument). `--requests`, `--repeats`, `--warmup`, `--load-seconds`, `--load-clients` and `--variants` change how much is measured.
- Exit codes: 0 done, 1 failed (including a mismatch, or the core holding another shape), 2 bad arguments.

## Data

All data lives in named volumes (`scrinium_postgres-data`, `scrinium_pgadmin-data`, `scrinium_solr-data`, `scrinium_seaweedfs-data`). `.\docker\down.ps1 -Volumes` deletes all of it.

Postgres must use a named volume on Windows: `initdb` cannot `chmod` an NTFS bind mount.

**After a Postgres major-version bump** (e.g. 17 -> 19 in `docker-compose.yml`), the new server can't read the old data files. Wipe once with `.\docker\down.ps1 -Volumes`, then run `.\docker\up.ps1` (it applies the migrations again). Keycloak re-imports the dev realm; Solr and SeaweedFS are wiped too, which keeps them consistent with the empty database.

## Troubleshooting

- **Ports refused from Windows, but `podman ps` shows them published.** The Podman machine is *rootful*. Rootful Podman publishes ports with firewall rules only (nothing listens in the VM), and WSL forwards only listening sockets to Windows. Rootless Podman (the default) runs a real listener, which WSL forwards. Switch the machine to rootless once:

  ```powershell
  podman machine stop
  podman machine set --rootful=false
  podman machine start
  podman system connection default podman-machine-default
  ```

  Both steps matter: `podman compose` talks to the machine's Docker API socket, which follows `--rootful`, not the default connection. Images and volumes live in a separate store per mode, so the next `up.ps1` downloads the images again. User-mode networking (`--user-mode-networking`) alone does **not** fix this.

- **Worker logs an error every poll and indexes nothing; the Solr field has the wrong definition.** The Solr core has fields that schemaless mode guessed (e.g. `bundle_id` as `text_general`) before the Worker could add the explicit ones, and Solr can't retype a field that holds documents. Stop the Worker, run `dotnet run --project src/Scrinium.Worker -- rebuild-search-index` (see "Rebuilding the search index"), then start the Worker again.
- **Low memory.** Solr and Keycloak heaps are capped (384 MB / 512 MB) for a 2 GB Podman machine. If containers get killed, raise the machine's memory: `podman machine set --memory 4096` (while stopped).
- **pgAdmin server login fails after changing `POSTGRES_USER`.** Update `Username` in [`pgadmin/servers.json`](pgadmin/servers.json) to match, then `.\docker\down.ps1` and `.\docker\up.ps1`.

## Files

| File | Purpose |
|---|---|
| `../docker-compose.yml` | Service definitions |
| `../.env.example` | Dev-only defaults, copied to `.env` |
| `container-tests.ps1` | Runs the container tests (TEST-2) against Podman or Docker |
| `search-benchmark.ps1` | Search ACL benchmark (SEARCH-7) on its own Solr container, or (SEARCH-12b, `-Engine opensearch`) on its own OpenSearch container; writes `docs/benchmarks/SEARCH-7.md` or `SEARCH-12-opensearch.md` |
| `DevStack.ps1` | Shared helpers: Podman/Docker detection, `.env` handling |
| `up.ps1` / `down.ps1` | Start (with migrations and user-secrets) / stop (`-Volumes` wipes data) |
| `get-dev-token.ps1` | Dev access token from Keycloak |
| `e2e-smoke.ps1` | End-to-end smoke test (upload -> Worker -> Solr access filter, outbox drained) |
| `ui-live-check.ps1` | UI live check (TEST-4): uploads a document, waits until it is processed, then drives the real desktop window headless against the API (clicks, keys, screenshots). Same prerequisites as `e2e-smoke.ps1` |
| `postgres/init/` | First-start SQL (creates the `keycloak` database) |
| `pgadmin/servers.json` | Preconfigured pgAdmin server |
| `keycloak/import/` | Realm, roles, users, clients |
