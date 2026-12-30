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
| OpenSearch | http://localhost:9200/ | `http://opensearch:9200/` | none: the security plugin is off (dev only, see [OpenSearch](#opensearch)). Index `scrinium`, created by the Worker on start. |
| OpenSearch Dashboards | http://localhost:5601/ | – | none (security plugin off, like the node). Web UI for the index: Discover and the Dev Tools console. Nothing in Scrinium calls it. |
| SeaweedFS S3 | http://localhost:8333/ | `http://seaweedfs:8333/` | access key `scrinium-dev-only`, secret key `scrinium-dev-only-secret` (from [`seaweedfs/s3.json`](seaweedfs/s3.json), dev only). Bucket `scrinium`, created by `up.ps1`. |
| SeaweedFS filer | http://localhost:8888/ | `http://seaweedfs:8888/` | none. Browse only (blobs are under `/buckets/scrinium/`): the apps use S3. Master UI: http://localhost:9333 |
| Gotenberg | http://localhost:3000/ | `http://gotenberg:3000/` | none. Converts Office and text files to PDF (CONV-1); only the processing worker calls it. |
| Tika | http://localhost:9998/ | `http://tika:9998/` | none. Reads file metadata and PDF page text (ING-5) and OCRs pages through its `ocr` preset (ING-3); only the processing worker calls it. |
| Keycloak | http://localhost:8180/admin | `http://keycloak:8080` | `admin` / `password` (realm `master`; set when Keycloak first creates its database, so a changed `.env` takes effect after `down.ps1 -Volumes`) |

App settings already match: `Search:OpenSearch:BaseUrl` = `http://localhost:9200/` (index `Search:OpenSearch:Index` = `scrinium`), `Storage:S3:ServiceUrl` = `http://localhost:8333/` (bucket `Storage:S3:Bucket` = `scrinium`), `Conversion:Gotenberg:BaseUrl` = `http://localhost:3000/` and `Extraction:Tika:BaseUrl` = `http://localhost:9998/` (processing worker). The S3 access keys are not in the app settings: `up.ps1` puts them in the user-secrets of the API and the processing worker (`Storage:S3:AccessKey`, `Storage:S3:SecretKey`).

Connection string (set in user-secrets by `up.ps1`):

```
Host=localhost;Port=5432;Database=scrinium;Username=scrinium;Password=scrinium-dev-only
```

For the DocumentGenerator console, set it and the S3 keys as environment variables instead:

```powershell
$env:ConnectionStrings__DefaultConnection = 'Host=localhost;Port=5432;Database=scrinium;Username=scrinium;Password=scrinium-dev-only'
$env:Storage__S3__AccessKey = 'scrinium-dev-only'
$env:Storage__S3__SecretKey = 'scrinium-dev-only-secret'
```

### Using another S3 store

The API and the processing worker work with any S3-compatible store. Set these for both (environment variables use `__` for `:`):

| Setting | Default | |
|---|---|---|
| `Storage:S3:ServiceUrl` | `http://localhost:8333/` in `appsettings.json` | The store's URL. Set it to an empty value for AWS S3, which is then found by region. |
| `Storage:S3:Region` | `us-east-1` | The region requests are signed for. |
| `Storage:S3:Bucket` | `scrinium` | **It must exist:** the apps never create it. |
| `Storage:S3:ForcePathStyle` | `true` | `false` puts the bucket in the host name, as AWS prefers. |
| `Storage:S3:AccessKey`, `Storage:S3:SecretKey` | none | Both, or neither for the AWS SDK's default credential chain (environment, profile, instance or container role). Never put them in `appsettings*.json`. |

The credentials need `s3:GetObject`, `s3:PutObject` and `s3:DeleteObject` on `arn:aws:s3:::<bucket>/*` and `s3:ListBucket` on `arn:aws:s3:::<bucket>`. `ListBucket` is required: without it S3 answers 403 instead of 404 for a missing key, so a missing rendition is an error instead of being rendered again. Encryption, versioning and lifecycle rules are the bucket's own settings.

## Keycloak (realm `scrinium`)

Imported from [`keycloak/import/scrinium-realm.json`](keycloak/import/scrinium-realm.json) on first start.

| | |
|---|---|
| OIDC authority (API on your machine) | `http://localhost:8180/realms/scrinium` |
| API audience | `scrinium-api` |
| Dev users | `user` / `password` (groups `scrinium-users`, `engineering`)<br>`admin` / `password` (groups `scrinium-admins`, `scrinium-users`, `finance`)<br>For testing Access tags, outside `scrinium-users` so they don't get the default Read on uploads (and can't upload): `engineer` / `password` (group `engineering`), `accountant` / `password` (group `finance`), `lawyer` / `password` (group `legal`), `clinician` / `password` (group `clinical`), `claims` / `password` (group `claims`), `auditor` / `password` (group `auditors`), `manager` / `password` (groups `finance` and `legal`), `outsider` / `password` (no groups). What each finds in the sample data is in `docs/SAMPLE_DATA.md` |
| Groups (fixed ids) | `scrinium-admins` `0b1c4d2e-0000-4000-8000-000000000a01` (the bootstrap admin group), `scrinium-users` `…a02` (the default upload group), `engineering` `…a03`, `finance` `…a04`, `legal` `…a05`, `clinical` `…a06`, `claims` `…a07`, `auditors` `…a08` |
| Clients | `scrinium-api` (bearer-only resource), `scrinium-dev` (public, password grant for scripts), `scrinium-desktop` (public, Authorization Code + PKCE; the desktop client signs in with it in an in-app web dialog, redirect `http://127.0.0.1/signin-callback`), `scrinium-swagger` (public, Authorization Code + PKCE; Swagger UI's Authorize button), `scrinium-membership` (confidential, service account with only `realm-management` `view-users`; the API reads users' group ids with it), `scrinium-import-dev` (confidential, client credentials, audience `scrinium-api`; a machine client for the Import service) |

The API identifies a caller by the token's issuer and `sub` (SEC-3): the first signed-in request creates a row in `Principals`, and its id, as `u_<id>`, is what ACLs and the index store. Keycloak's built-in mappers can only put group names or paths in a token, never group ids, so the API reads each user's groups from Keycloak's admin API (`GET /admin/realms/scrinium/users/{sub}/groups`) as the `scrinium-membership` client, keeps them for 60 seconds, and replaces the user's rows in `Memberships` on every new token; each group becomes `g_<id>` of its own principal. If Keycloak can't be asked, the API answers 503 with `Retry-After` rather than guess. The client's secret is a dev default in the realm file and `.env` (`SCRINIUM_MEMBERSHIP_CLIENT_SECRET`); `up.ps1` stores it as the API's user-secret `Authentication:Providers:0:Keycloak:ClientSecret`. Roles (realm roles, `role`, `department`) are no longer in the token: Scrinium maps groups to its own roles.

Get a token:

```powershell
.\docker\get-dev-token.ps1                    # user; prints the token and its claims
.\docker\get-dev-token.ps1 -User admin
$token = .\docker\get-dev-token.ps1 -Quiet    # token only
$response = .\docker\get-dev-token.ps1 -Raw  # whole response, incl. refresh_token (used by ui-live-check.ps1)
```

The issuer (`iss`) is the URL used to request the token: `http://localhost:8180/...` from your machine, `http://keycloak:8080/...` from inside the container network.

**Swagger UI:** with the API running in Development, open `http://localhost:5233/swagger` (use `localhost`, not `127.0.0.1`: the redirect address must match), click **Authorize**, then **Authorize** again in the dialog, and sign in as a dev user. The client id is `Swagger:ClientId` in `appsettings.Development.json`; without one, or without a Keycloak provider, there is no button.

**Session lifetimes** (set in the realm file): access tokens last 5 minutes (`accessTokenLifespan`), and a session ends after 30 minutes without a token renewal (`ssoSessionIdleTimeout`) or after 10 hours in any case (`ssoSessionMaxLifespan`). Refresh tokens rotate: each renewal returns a new one and the old one stops working (`revokeRefreshToken`, `refreshTokenMaxReuse` 0). The desktop client renews its access token with the refresh token before it expires (UI-6), and "Sign out" revokes the refresh token, which ends the session (Keycloak admin console: realm `scrinium` > Sessions). A realm imported before these settings existed falls back to Keycloak's default 30-minute idle timeout, shorter than the token, and renewal then fails: re-import it as described below.

**Changed the realm file?** Keycloak only imports a realm that doesn't exist yet. Either wipe everything with `.\docker\down.ps1 -Volumes`, or delete just the realm and restart Keycloak:

```powershell
podman exec scrinium-keycloak /opt/keycloak/bin/kcadm.sh config credentials --server http://localhost:8080 --realm master --user admin --password password
podman exec scrinium-keycloak /opt/keycloak/bin/kcadm.sh delete realms/scrinium
podman compose restart keycloak
```

To add only a new client (here `scrinium-swagger`) and keep everything else, sign `kcadm.sh` in with the first line above, then:

```powershell
$realm = Get-Content .\docker\keycloak\import\scrinium-realm.json -Raw | ConvertFrom-Json
$realm.clients | Where-Object clientId -eq 'scrinium-swagger' | ConvertTo-Json -Depth 10 |
  podman exec -i scrinium-keycloak /opt/keycloak/bin/kcadm.sh create clients -r scrinium -f -
```

## End-to-end smoke test

Checks the whole path: upload through the API (202 Accepted), the processing worker, outbox, Worker, OpenSearch index and its access filter.

```powershell
.\docker\up.ps1                                                # also applies the migrations
dotnet run --project src\Scrinium.API --launch-profile http   # terminal 2
dotnet run --project src\Scrinium.Worker                       # terminal 3
dotnet run --project src\Scrinium.Processing                   # terminal 4
.\docker\e2e-smoke.ps1                                         # -User admin, -ApiUrl, -TimeoutSeconds
.\docker\ui-live-check.ps1                                     # the desktop window against the API; -Only <check>, -Output <dir>
```

It uploads a unique PDF as `user` (so de-duplication never reuses an earlier file), polls `GET /api/documents/uploads/{jobId}` until the processing worker reports `Ready`, waits for the Worker, then checks that the OpenSearch index returns every sheet of the new bundle for the user's tokens (read from `Principals` and `Memberships`) and none for an unrelated token, that every sheet carries its bundle's tokens and no bundle document exists, and that the outbox has no unprocessed messages. Exit code 0 means every check passed.

## Rebuilding the search index

`scrinium` is an alias. Behind it is one concrete index, `scrinium-yyyyMMddHHmmss` (UTC). A rebuild (ADMIN-1) creates a new concrete index from the current mapping (`OpenSearchMapping`) and copies every sheet from PostgreSQL into it. It then gives the new index the live index's replicas and refresh interval, waits until it is as healthy as the live one, moves the alias in one step and deletes the old index. Search keeps answering from the old index the whole time.

While it runs, the indexer writes each change to both indexes. The backfill reads each bundle under the same advisory locks the indexer takes, so a sheet that changes during the rebuild ends up in its current state in the new index.

When to rebuild: the Worker logs "The search index mapping is out of date; index changes wait until an admin rebuilds the index: Field '…' of index '…' is …, not …. Rebuild the search index." (a change OpenSearch can't apply to an existing field), after any change to a field's type or analyzer, to change the number of shards, or whenever the index and PostgreSQL disagree.

```powershell
# From the command line; a running Worker is fine (only one rebuild runs at a time, and a Worker may take it over):
dotnet run --project src/Scrinium.Worker -- rebuild-search-index
# -> "Rebuild done: <n> sheets in scrinium-<time>." (exit code 0; 1 and a message on stderr when it fails or is cancelled)

# Or through the API, as a System administrator (permission system.maintain); a running Worker does the work:
#   POST   /api/admin/search-index/rebuilds          body {} or {"shards":2,"replicas":1}; 202, 409 if one is active
#   GET    /api/admin/search-index                   live index, counts, settings, mapping, active and recent rebuilds
#   DELETE /api/admin/search-index/rebuilds/{id}     cancel: the new index is deleted, the alias stays
#   PUT    /api/admin/search-index/settings          {"replicas":0,"refreshInterval":"1s"} on the live index
#   GET    /api/admin/search-cluster                 nodes, shards and why a shard is unassigned
```

Notes:
- **New changes wait while the mapping is out of date.** The search indexer stops claiming changes until a rebuild is building (then it writes them to the new index) or the mapping matches again. Nothing is lost: they stay in the outbox. The status bar shows "Search index needs a rebuild; new changes wait".
- **Settings.** A rebuild keeps the live index's shards, replicas and refresh interval unless the API request names other shards or replicas. On one node, more than 0 replicas leaves the index yellow (the replica has nowhere to go); the settings answer warns about it.
- **A Worker that stops mid-rebuild** loses its 2-minute lease, and the next Worker (or the command) resumes from the last saved bundle.
- It re-indexes from PostgreSQL; it doesn't re-extract file metadata. Sheets it can't build (a missing source file) are skipped and logged, as the indexer does.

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

Several Workers can run side by side: the indexer's advisory locks (ARCH-2c) keep one from writing a bundle's older state over a newer one in the index. A rebuild (see "Rebuilding the search index") still repairs an index that drifted for any other reason.

**Dead letters:** a delivery that failed 5 times is no longer retried. The Worker logs an error when that happens, and a warning with the count at every hourly retention run. List them with:

```powershell
podman exec scrinium-postgres psql -U scrinium -d scrinium -c "select * from outbox_dead_letters"
```

There is no retry command yet; after fixing the cause, a rebuild re-indexes everything.

## Processing worker and ingestion jobs

An upload (ARCH-3) stores the file and answers `202 Accepted` with a `jobId`; the sheets come later. `src/Scrinium.Processing` claims the `IngestionJobs` rows with a lease (`FOR UPDATE SKIP LOCKED`, like the outbox) and runs each through its stages: **Split** (page images and page count), **Extract** (file metadata and page text, from Tika), **Attach** (sheets added to the bundle, `SheetIndexed` events written), then **Done**. `GET /api/documents/uploads/{jobId}` reports `Processing`, `Ready` or `Failed`. It wakes on a PostgreSQL notification (channel `scrinium_ingestion`, sent by a trigger when a job is added or rescheduled) and otherwise polls every `PollInterval`.

A stage that throws is retried after 10 s, 20 s, 40 s… (at most 5 minutes) until `MaxAttempts`; then the job is `Failed`. A file that can't be read (no pages, missing blob) fails at once. When the only upload into a new document fails, that empty document is deleted.

Settings (section `Processing`):

| Setting | Default | What it does |
|---|---|---|
| `Processing:Concurrency` | `2` | Jobs one processing worker runs at the same time. With 2, a small upload doesn't wait behind a long scan. |
| `Processing:Ocr:Concurrency` | `4` | Pages read by OCR at the same time, across all jobs of the worker (ING-12). At least 1, or the worker doesn't start. See "Sizing the processing worker". |
| `Processing:Barcodes:Enabled` | `true` | Whether the barcodes on each page are read (ING-8). It takes about 0.2 s a page. Off, uploads are faster and have no barcodes; turning it on later doesn't read earlier uploads. |
| `Processing:Barcodes:Formats` | all but ITF of any length and MaxiCode | The types to read, as a list (`Processing__Barcodes__Formats__0=qr`): `code128`, `code39`, `code93`, `codabar`, `ean13`, `ean8`, `upc_a`, `upc_e`, `data_bar`, `itf14`, `itf`, `qr`, `micro_qr`, `rectangular_micro_qr`, `data_matrix`, `pdf417`, `micro_pdf417`, `aztec`, `maxi_code`. An unknown name stops the worker at startup. |
| `Processing:UploadConcurrency` | `16` | Thumbnails and page PDFs stored at the same time, across all jobs of the worker (STOR-6). At least 1, or the worker doesn't start. |
| `Processing:LeaseDuration` | `00:10:00` | How long a claim is held. A worker that dies leaves its jobs until the lease runs out; then another takes them. |
| `Processing:PollInterval` | `00:00:05` | Longest wait between claims when no notification arrives. |
| `Processing:MaxAttempts` | `5` | Attempts before a job is `Failed`. Waiting for a busy Tika uses none (ISSUE-18). |

Calls to OpenSearch from the API, the Worker and the processing worker are retried 3 times with backoff on network errors, timeouts and 5xx (ARCH-3c), with a per-attempt and per-call timeout (10 s / 30 s). Change them under `Http:Resilience:Search`, e.g. `Http__Resilience__Search__AttemptTimeout__Timeout=00:00:20`. Blob storage uses the AWS SDK's own retries: `Storage:S3:MaxRetries` (3) and `Storage:S3:AttemptTimeout` (`00:01:00`, per attempt; there is no whole-call timeout).

Several processing workers can run against the same database. See the queue with:

```powershell
podman exec scrinium-postgres psql -U scrinium -d scrinium -c "select * from ingestion_queue"
```

### Sizing the processing worker

How fast scans are read depends on Tika's **forks**, the child processes that parse files and run Tesseract. Nothing is sized to the hardware automatically; set these together:

1. **Forks:** `pipes.numClients` in the Tika config. Tika's own rule is `numClients × 2 + 2 ≤ cores`. Unset, as in the dev stack, Tika takes about half the cores but at most 4, so a bigger server gains nothing until it is set.
2. **Memory:** each fork needs its Java heap (`pipes.forkedJvmArgs`, at most 1 GB here) plus one Tesseract process. Measured with dense 300 DPI pages: up to 430 MB per fork, 135 MB per Tesseract and 330–420 MB for the server. Plan for the full heap: a big PDF can fill it.
3. **Pages at once:** `Processing:Ocr:Concurrency` × the number of processing workers ≈ `numClients`. More only makes pages wait; a full Tika slows uploads down but loses no text (ISSUE-18). Fewer leaves forks idle. Extract uses the same forks, so a fork or two more than pages keeps text PDFs moving while scans are read.
4. **Jobs at once:** `Processing:Concurrency`. It doesn't make OCR faster, because all jobs share the page limit; it lets small uploads pass a long scan. Each job can hold a source file and a render child process in memory. With as many long scans as slots, other uploads still wait (ING-7).
5. **A shared server:** give the Tika container CPU and memory limits (`--cpus`, `--memory`), or OCR takes the cores that PostgreSQL and OpenSearch need.

Measured on the dev machine (32 logical processors, Podman VM with 16 GB; `docs/benchmarks/ING-12.md`), with as many pages at once as forks:

| Forks | Time per page | Peak memory of Tika, all processes |
|---:|---:|---:|
| 4 | 0.71–0.72 s | 2.5 GB |
| 8 | 0.44–0.46 s | 4.6 GB |
| 12 | 0.38–0.41 s | 6.9 GB |

These are examples from one machine, not targets, and the gain gets smaller with every fork. More than 12 forks, dedicated Linux servers and several workers sharing one Tika are untested: measure there.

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

The `-full` image carries Tesseract 5.5.0 and the `deu eng fra ita jpn osd spa` language packs. Tika 4.x reads no per-request headers for OCR or attachments (the 3.x `X-Tika-OCRskipOcr` and `X-Tika-Skip-Embedded` are ignored), so the server config turns OCR off and skips attachments for every request, and turns OCR on only in the named preset `ocr` (ING-3). The processing worker's `TikaOcr` calls `PUT tika/preset/ocr/xml` with one page as a one-page PDF and gets that page's OCR words as hOCR inside the XHTML (word boxes, lines, confidences; VIEW-2), from which it builds the page text and the invisible text layer; a client can pick the preset by name but can't send parser settings (`allowPerRequestConfig` is off, so `/tika/config/*` answers 403). Try it with `curl -T page.pdf -H "Content-Type: application/pdf" -H "Accept: text/xml" http://localhost:9998/tika/preset/ocr/xml`.

Settings are in `docker/tika/tika-config.json` (Tika 4.x reads only JSON), mounted read-only at `/tika-config.json` (the container tests copy in the same file; `TikaConfigTests` checks its values). Tika reads them only when it starts, so after a change run `podman restart scrinium-tika`:

| Setting | Why |
|---|---|
| `parse-context.timeout-limits.totalTaskTimeoutMillis` 60000 | Tika stops a parse after 60 s and answers 503. It parses in forked child processes, so a hang or an out-of-memory restarts a child, not the server. The client's timeout (`Http:Resilience:Extraction`, 90 s) is longer, so Tika gives up first. |
| `pipes.forkedJvmArgs` `-Xmx1g` | Each child's heap. Tika 4.x starts several children (4 on the 32-core dev machine, sized by core count), so allow about 1 GB per child plus the server. `pipes.numClients` sets their number ("Sizing the processing worker"). |
| `pipes.maxWaitForClientMillis` 20000 | How long a request waits for a free child before Tika answers 429 (Tika's default: 60 s). 20 s of waiting and 60 s of parsing fit in the client's 90 s, so a page that waited doesn't time out while Tika still reads it (ISSUE-18). |
| `parse-context.text-recognizers.enabled` `false` | No OCR on `meta` and `tika/xml`: a text PDF never waits for Tesseract. |
| `parse-context.skip-embedded-document-selector` | Attachments in a file add no text, pages or metadata. |
| `server.endpoints` `meta`, `tika`, `version` | Only the routes the processing worker calls, plus `/version` for the health check. Every other route answers 404. The preset routes (`tika/preset/<name>/…`) belong to `tika`; an unknown preset is a 404. |
| `presets.ocr` | Laid over `parse-context` (so the 60 s limit and the skipped attachments still apply): `text-recognizers.enabled` `true`; `pages.text` `OCR` (render every page and read it with Tesseract, ignoring any text layer; the processing worker sends only pages that need it); `pages.render.dpi` 300; `tesseract-ocr-parser.language` `eng+deu`; `tesseract-ocr-parser.outputType` `HOCR` (word positions, same words as the text output, no measurable extra time: `docs/benchmarks/VIEW-2.md`; keep `applyRotation` off, or the boxes stop matching the page). Measured in `docs/benchmarks/ING-3.md`: 0.4–2 s per page, about 20% more for `deu` than `eng` alone. Pages turned 90° or 180° are read without any setting (Tesseract's default page segmentation detects the orientation). Tesseract uses several cores per page; 4 children OCRing at once ran at almost full speed on the 32-core dev machine. |

What Tika answers for each kind of file (measured, not guessed) is in `docs/benchmarks/ING-5.md` ("Re-run on Tika 4.3.0"): for a PDF that needs a password or an empty file, `tika/xml` answers 422 and `meta` answers 200 with a `tk:exception:container-exception` key; either way the file is stored without metadata or text. Tika 4.x picks its parser from the bytes, so bytes that aren't the declared type are parsed as what they are; `TikaExtractor` keeps page texts only when Tika read a PDF. (The client sends the type the API checked, so this doesn't happen in the pipeline.) A truncated PDF is a 200 with the pages Tika could recover. When a parse times out, Tika answers 503; the processing worker's stage retries it. The dev stack has outbound network access; a deployment should give Tika none (OPS item in `PLAN.md`).

## OpenSearch

The search index (SEARCH-14; chosen over Solr in SEARCH-12, see `docs/OPENSEARCH_EVALUATION.md`). `up.ps1` starts it with the rest of the stack; on its first start the Worker creates the `scrinium` alias and a concrete index `scrinium-<time>` behind it (`OpenSearchIndexInitializer`), and on every start it adds mapped fields the live index lacks.

- **`vm.max_map_count`:** OpenSearch refuses to start below 262144. On Windows the setting belongs to the Podman machine, not to Windows. Check it with `podman machine ssh "sysctl vm.max_map_count"` (this machine had 1048576 on 2026-12-21). If it is lower, set it until the next restart with `podman machine ssh "sudo sysctl -w vm.max_map_count=262144"`. To keep it, add `vm.max_map_count=262144` to `/etc/sysctl.d/99-opensearch.conf` inside the machine.
- **Security plugin off (dev only):** `DISABLE_SECURITY_PLUGIN=true` and `DISABLE_INSTALL_DEMO_CONFIG=true` run the single local node over plain HTTP without a login. Otherwise OpenSearch 2.12+ needs `OPENSEARCH_INITIAL_ADMIN_PASSWORD` and TLS. Never run a shared or reachable node like this. SEC-4 covers TLS; the client has no cluster login yet (PLAN.md).
- **Heap:** 1 GiB in compose (`OPENSEARCH_JAVA_OPTS`), 512 MiB in the container tests.
- **Data:** volume `scrinium_opensearch-data`; `down.ps1 -Volumes` deletes it with the rest.
- **Look inside:** `curl "http://localhost:9200/scrinium/_count"`, `curl "http://localhost:9200/scrinium/_mapping?pretty"`, or `curl "http://localhost:9200/_cat/aliases/scrinium?v"` for the concrete index behind the alias. Every document is routed by its bundle id, so a get by id needs `?routing=<bundleId>`.
- **Dashboards:** http://localhost:5601/ (`opensearch-dashboards`; it requires the same major.minor version as the node, so bump both together). Dev Tools runs the same queries as `curl` (e.g. `GET scrinium/_mapping`). `up.ps1` creates the index pattern `scrinium` (time field `uploaded_at`) and makes it the default, so Discover works right away. The pattern lives in the `.kibana` index on the node; `down.ps1 -Volumes` deletes it and the next `up.ps1` creates it again. If a new field is missing in Discover, refresh the field list under Dashboards Management > Index patterns.

## Container tests

`tests/Scrinium.Containers.Tests` (TEST-2) tests the code only real services can check: the outbox claim (`FOR UPDATE SKIP LOCKED`), the `NOTIFY` trigger and listener, the dead-letter view, retention, the document number sequence and the EF migrations on PostgreSQL; schema setup, indexing, ACL-filtered search, highlighting, bundle deletes, the strict mapping, `_bulk` item failures, the reset and the `cardinality` count's error on OpenSearch; blob round trips through SeaweedFS's S3 gateway; conversions of Office and text files to PDF on Gotenberg; metadata and page text on Tika. The tests start their own containers with [Testcontainers](https://dotnet.testcontainers.org/), one per service per run, on random ports, so they run whether the dev stack is up or not and never touch its data.

```powershell
.\docker\container-tests.ps1                          # all of them (about a minute with a warm build)
.\docker\container-tests.ps1 -Filter OutboxClaimTests # one class (FullyQualifiedName~ when there is no operator)
.\docker\container-tests.ps1 -TimeoutMinutes 30       # time limit for the whole run (default 15)
```

- **Off by default.** The tests run only when `SCRINIUM_CONTAINER_TESTS=1`. A plain `dotnet test` reports them as *skipped* and starts no container; that skipped count is expected. With the variable set, a missing or broken runtime **fails** the tests, never skips them.
- **What the script does:** finds the Docker-compatible endpoint and sets `DOCKER_HOST` (on Windows `npipe://./pipe/podman-machine-default`, from `podman machine inspect`; an existing `DOCKER_HOST` wins), sets `TESTCONTAINERS_RYUK_DISABLED=true` with Podman (rootless Podman can't give the Ryuk cleanup container the socket mount it needs), sets the variable and a session id, pulls missing images, runs `dotnet test` on the project and kills it after the time limit (a hung xUnit v3 test isn't stopped by `--blame-hang-timeout`, ISSUE-10). Every container carries the label `scrinium.tests.session=<id>`; with Ryuk off the fixtures remove their containers, and the script then removes any still labelled with its session id, only those. Exit codes: 0 passed, 1 a test failed, the run timed out or the runtime is unreachable, 2 bad arguments.
- **Images** are the dev stack's, held in `ContainerImages` and checked against `docker-compose.yml` by `ContainerImagesTests` (a plain test). Change both together, then run the container tests: they are the check that an upgraded image still works. For Tika, `TikaOcrTests` also covers what reading crooked scans needs from Tesseract (confidence, line slope, sideways angle, word positions; ING-10).
- **Isolation:** each PostgreSQL test class gets its own database with the real migrations applied; each OpenSearch test class gets its own index names on one single-node container (security off, like the compose service); SeaweedFS tests use their own keys in the bucket `scrinium-tests`, with app keys limited to that bucket.
- **Running them by hand** (e.g. from an IDE): set `DOCKER_HOST`, `TESTCONTAINERS_RYUK_DISABLED=true` and `SCRINIUM_CONTAINER_TESTS=1`, then `dotnet test tests/Scrinium.Containers.Tests`. Containers of a run you kill are left behind: `podman ps -a --filter label=scrinium.tests.session` lists them.

## Search benchmark

`search-benchmark.ps1` measures search with the ACL filter Scrinium uses (tokens copied onto every sheet, SEARCH-7 variant C) on one index with about 10M synthetic sheets, and writes `docs/benchmarks/search-benchmark.md`. It runs `src/Scrinium.SearchBenchmark` against its own container, `scrinium-bench-opensearch`: the compose OpenSearch image, single node, security off, index `scrinium-bench` with one primary shard and no replicas, host port **9201**, volume `scrinium-bench-opensearch`. It never touches `scrinium-opensearch` or its data, and works whether the dev stack is up or not. The reports of earlier runs (SEARCH-7 and SEARCH-9 on Solr, SEARCH-12 on both engines) stay in `docs/benchmarks/`.

```powershell
.\docker\search-benchmark.ps1                          # generate 10M sheets, then measure (hours)
.\docker\search-benchmark.ps1 -Phase generate          # load the data only (the index survives between runs)
.\docker\search-benchmark.ps1 -Phase run               # measure the loaded index and rewrite the report
.\docker\search-benchmark.ps1 -Sheets 200000           # a smaller size; -Phase run needs the same -Sheets and -Seed
.\docker\search-benchmark.ps1 -Heap 6g                 # OpenSearch heap (default 4g); recreates the container, keeps the volume
.\docker\search-benchmark.ps1 -Phase run -- --requests 10   # more tool options after --
.\docker\search-benchmark.ps1 -Remove                  # delete the container and its volume, nothing else
.\docker\search-benchmark.ps1 -Report docs\benchmarks\x.md -- --title "My run"  # another report file and title
```

- **The request** is the production one (`OpenSearchSearchService.BuildSearchBody`), and the bundle count comes from `cardinality`, so a checked count may be off by up to 1% (the report gives the largest error).
- **Correctness:** every empty search's hit count is checked against the generator's count of bundles the user may see, within that error; a larger mismatch stops the run with exit code 1.
- **Comparing runs:** every run ends by measuring ACL changes, which re-index up to 1.6M sheets, so the next run on the same index sees deleted documents and other segments (back-to-back Solr runs got 20–30% slower, SEARCH-9). To compare two versions of a query, run `-Phase generate` before each measured run (about 5 minutes for 10M sheets).
- **Memory:** on Windows the Podman machine runs in WSL, which gets half the host's memory by default; `podman machine list` shows a `MEMORY` value that WSL ignores, and `podman machine set --memory` is refused for WSL machines. `podman machine ssh free -m` shows what the machine really has. To change it, set `memory=` under `[wsl2]` in `%UserProfile%\.wslconfig` and run `wsl --shutdown`.
- **The report** keeps everything after its "End of the generated part" line, so the hand-written summary survives a new run.
- **Other data shapes:** the tool takes `--mean-bundle-size`, `--containers`, `--users`, `--departments`, `--roles`, `--wide-roles`, `--override-share`, `--words-per-page` and `--vocabulary` (see `--help` output on a bad argument). `--requests`, `--repeats`, `--warmup`, `--load-seconds`, `--load-clients` change how much is measured.
- Exit codes: 0 done, 1 failed (including a mismatch, or the index holding another shape), 2 bad arguments.

## Sample data

`seed-sample-data.ps1` fills the stack with the synthetic sample document set (TEST-5): business and medical documents in every accepted format, uploaded through the API by `user` and `admin` and processed like any upload. The planted search targets, export mode and the manifest columns are in `docs/SAMPLE_DATA.md`. It needs the stack, the API, the Worker and the processing worker running (as for `ui-live-check.ps1`); it checks that the API answers and says what to start if it doesn't.

```powershell
.\docker\seed-sample-data.ps1                          # documents 1 to 1000 (seed 1); a second run says "already loaded"
.\docker\seed-sample-data.ps1 -Count 100000            # extend the set; documents already loaded are skipped
.\docker\seed-sample-data.ps1 -ScanShare 0.1           # also make 10% of the background documents scans (OCR load)
.\docker\seed-sample-data.ps1 -Count 1000000 -Fast     # quick demo set: documents 101 and up are one-page text PDFs
.\docker\seed-sample-data.ps1 -MaxInFlight 50          # pause uploading while 50 jobs are processing (default 200)
.\docker\seed-sample-data.ps1 -Uploads 8              # send 8 files at once (default 4, at most 64)
.\docker\seed-sample-data.ps1 -SpreadDays 0            # keep the real upload dates (default: spread over 190 days)
.\docker\seed-sample-data.ps1 -Force                   # ignore the progress file and load the set again
.\docker\seed-sample-data.ps1 -OutputFolder C:\export  # write the files to a folder instead; nothing needs to run
```

To show searches on System status, `search-load.ps1` (ADMIN-4) searches these documents the way desktop users do: `.\docker\search-load.ps1` runs for 10 minutes at 60 searches a minute in a wave, and Ctrl+C ends it.
It needs the stack, the API and the Worker; `-Duration 2m`, `-Rate 300` and `-Pattern steady` change the load.

- **Fresh data:** `.\docker\down.ps1 -Volumes`, `.\docker\up.ps1`, start the three services, run the script.
- **Types, tags, statuses and dates.** New bundles get document types, Tags, Access tags, statuses, assignees and dates (WORK-1), and the upload dates are spread over the last 190 days (`docs/SAMPLE_DATA.md` "Types, tags, statuses and dates"). The server alone sets the upload date, so the script changes it afterwards in the local dev database (connection from `.env`) and then has the search index rebuilt, because nothing else tells the index. With a large set the rebuild takes a while; its progress is printed. If a rebuild is already running, the script waits for it and asks for its own. `-SpreadDays 0` keeps the real dates and is required when `-Api` isn't this machine.
- **Resuming.** Progress is kept in `artifacts\seed\progress-<seed>.json` after every accepted upload. Stopped with Ctrl+C (or killed), the same command continues where it stopped, including dates not written yet and a rebuild still due. Another `-SpreadDays` than before is refused until `-Force`. After `down.ps1 -Volumes` the progress file is stale and the next run starts again from document 1. Sample documents in the stack without a progress file make the run stop unless `-Force`.
- **Output.** A line every 100 documents and every 30 s (`source files: uploaded 400/1000, ready 200, failed 0, in flight 200, 81 source files/min (62 bundles/min, 242 sheets/min), ETA 9 min`; a bundle counts once all its files are ready), then a summary such as `Uploaded 1000, Ready 1000, Failed 0, Bundles 774, indexed 774, 3254 sheets in 0:11:20, 88 source files/min (68 bundles/min, 287 sheets/min)`. At the end it checks that a search for `scriniumsample` counts every bundle. Exit 0 means all loaded and indexed; 1 means a failed upload or job, an index mismatch, no progress for 10 minutes, or sample documents without progress; 2 means bad arguments.
- **Scale.** 1,000 documents are about 3,250 pages and 10 MB and take about 11 minutes with one processing slot (`docs/benchmarks/TEST-5.md`). 100,000 would be about 325,000 pages and 1 GB and, at the same rate, about 19 hours; more processing slots or workers shorten it.
- **Barcodes.** About 30% of the background PDFs and scans, picked at random from the seed, carry a barcode (ING-8; `docs/SAMPLE_DATA.md`). A stack loaded before that has none: reset it and load it again.
- **Fast demo set.** `-Fast` makes every background document (101 and up) a one-page PDF with a text layer, the quickest upload to process: no conversion (Gotenberg), no OCR, one page to split and extract. The 100 core documents and their search targets stay as designed. A fast set is its own set: progress or an export made without `-Fast` (or with it) is refused the other way until `-Force`. It can't be combined with `-ScanShare`. With millions of documents the Keycloak session limit below applies; rerun the same command to resume.
- **Loading 100,000 documents.** The processing worker runs two jobs at a time unless told otherwise, and the seed script doesn't start it, so set its slots where you start it: `$env:Processing__Concurrency = 16; dotnet run --project src\Scrinium.Processing`. Then run `.\docker\seed-sample-data.ps1 -Count 100000 -Fast -Uploads 8`. Measured with 2,000 documents: about 1,500 a minute, so roughly 70 minutes for 100,000 if the rate holds (`docs/benchmarks/TEST-5.md`).
- **Tokens.** The script gets both users' tokens and refresh tokens from Keycloak and passes them through environment variables only; the generator renews them before they expire. Keycloak's dev realm ends a session after 10 hours, so a longer run stops with a token error; run the same command again to resume with new tokens.

## Linux VM

`linux-vm.ps1` runs the desktop app on a real Linux desktop (a Hyper-V VM or another machine reachable over SSH) against the API and Keycloak on this host. It builds a self-contained `linux-x64` copy into `artifacts\linux-vm` (with its own `obj` folders, so the normal Windows build isn't touched). It copies the build to `~/scrinium` on the VM over SSH and starts it on the VM's desktop.

The app reaches the API and Keycloak through an SSH tunnel opened from this host. On the VM, `localhost:5233` and `localhost:8180` lead back here. The tunnel is needed because the stack and the API listen on loopback only, and because the API accepts tokens only when their issuer is `http://localhost:8180/realms/scrinium`. Keycloak names the issuer after the host the client used, so the VM must reach it as `localhost` too. Opening the tunnel from here needs no firewall rule and no admin rights on Windows.

One-time setup on the VM (Fedora):

```bash
sudo dnf install openssh-server webkit2gtk4.1 libICE libSM fontconfig libicu dejavu-sans-fonts
sudo systemctl enable --now sshd
ip -4 addr show eth0        # the address for -VmHost
```

Then, with the stack and the API (and the Worker and processing worker, for search and uploads) running here, and signed in to the VM's desktop:

```powershell
.\docker\linux-vm.ps1 -VmHost 192.168.176.20 -VmUser me            # build, copy, start; returns when the app closes
.\docker\linux-vm.ps1 -VmHost 192.168.176.20 -VmUser me -NoBuild   # copy and start the last build
.\docker\linux-vm.ps1 -VmHost 192.168.176.20 -VmUser me -NoLaunch  # copy, then only hold the tunnel open
.\docker\linux-vm.ps1 -BuildOnly                                   # build only
```

- **Passwords.** Without a key, SSH asks for the VM password twice (copy, then start). To set up a key once: `ssh-keygen -t ed25519`, then `Get-Content $HOME\.ssh\id_ed25519.pub | ssh me@192.168.176.20 "mkdir -p ~/.ssh && cat >> ~/.ssh/authorized_keys"`.
- **Desktop session.** The app is started with `systemd-run --user` so it runs in the signed-in desktop session (an SSH shell has no display). The VM user must be signed in to the desktop.
- **The VM's address.** With Hyper-V's Default Switch it can change after a restart; check it again with `ip -4 addr` when SSH can't connect.
- **X11 and Wayland.** The app uses Avalonia's X11 backend. On a Wayland session (Fedora GNOME has no X11 session any more) it runs through XWayland. For a native X11 session, install one (e.g. `sudo dnf group install xfce-desktop`) and pick it at the login screen.

## Data

All data lives in named volumes (`scrinium_postgres-data`, `scrinium_pgadmin-data`, `scrinium_opensearch-data`, `scrinium_seaweedfs-data`). `.\docker\down.ps1 -Volumes` deletes all of it.

Postgres must use a named volume on Windows: `initdb` cannot `chmod` an NTFS bind mount.

**After a Postgres major-version bump** (e.g. 17 -> 19 in `docker-compose.yml`), the new server can't read the old data files. Wipe once with `.\docker\down.ps1 -Volumes`, then run `.\docker\up.ps1` (it applies the migrations again). Keycloak re-imports the dev realm; OpenSearch and SeaweedFS are wiped too, which keeps them consistent with the empty database.

## Troubleshooting

- **Ports refused from Windows, but `podman ps` shows them published.** The Podman machine is *rootful*. Rootful Podman publishes ports with firewall rules only (nothing listens in the VM), and WSL forwards only listening sockets to Windows. Rootless Podman (the default) runs a real listener, which WSL forwards. Switch the machine to rootless once:

  ```powershell
  podman machine stop
  podman machine set --rootful=false
  podman machine start
  podman system connection default podman-machine-default
  ```

  Both steps matter: `podman compose` talks to the machine's Docker API socket, which follows `--rootful`, not the default connection. Images and volumes live in a separate store per mode, so the next `up.ps1` downloads the images again. User-mode networking (`--user-mode-networking`) alone does **not** fix this.

- **Worker logs "The search index mapping is out of date; index changes wait…".** The live index has a field whose type or analyzer the code no longer uses, and OpenSearch can't change a mapped field. Search still works, but new changes wait. Run a rebuild (see "Rebuilding the search index"); the Worker resumes by itself once it is building.
- **Worker stops on start with "OpenSearch has an index named 'scrinium', which is now the alias's name".** The data is from before the alias (ADMIN-1). Reset the dev stack: `.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`.
- **A rebuild fails with "The new index stayed yellow (the live index is green)".** The new index's replicas couldn't be placed. `GET /api/admin/search-cluster` says why for each unassigned shard; lower the replicas or add nodes, then rebuild again.
- **Low memory.** OpenSearch and Keycloak heaps are capped (1 GiB / 512 MB); give the Podman machine at least 4 GB. If containers get killed, raise the machine's memory: `podman machine set --memory 4096` (while stopped).
- **pgAdmin server login fails after changing `POSTGRES_USER`.** Update `Username` in [`pgadmin/servers.json`](pgadmin/servers.json) to match, then `.\docker\down.ps1` and `.\docker\up.ps1`.

## Files

| File | Purpose |
|---|---|
| `../docker-compose.yml` | Service definitions |
| `../.env.example` | Dev-only defaults, copied to `.env` |
| `container-tests.ps1` | Runs the container tests (TEST-2) against Podman or Docker |
| `search-benchmark.ps1` | Search ACL benchmark on its own OpenSearch container; writes `docs/benchmarks/search-benchmark.md` |
| `DevStack.ps1` | Shared helpers: Podman/Docker detection, `.env` handling |
| `up.ps1` / `down.ps1` | Start (with migrations and user-secrets) / stop (`-Volumes` wipes data) |
| `get-dev-token.ps1` | Dev access token from Keycloak |
| `e2e-smoke.ps1` | End-to-end smoke test (upload -> Worker -> OpenSearch access filter, outbox drained) |
| `ui-live-check.ps1` | UI live check (TEST-4): uploads a document, waits until it is processed, then drives the real desktop window headless against the API (clicks, keys, screenshots). Same prerequisites as `e2e-smoke.ps1` |
| `seed-sample-data.ps1` | Sample document set (TEST-5): loads synthetic documents through the API, resumable, or writes them to a folder with `-OutputFolder` (see "Sample data") |
| `search-load.ps1` | Search load (ADMIN-4): sends the desktop's own search requests through the API, to watch on System status (see "Sample data") |
| `linux-vm.ps1` | Builds the desktop app for Linux, copies it to a VM over SSH and starts it there, tunnelling the API and Keycloak to this host (see "Linux VM") |
| `postgres/init/` | First-start SQL (creates the `keycloak` database) |
| `pgadmin/servers.json` | Preconfigured pgAdmin server |
| `keycloak/import/` | Realm, roles, users, clients |
