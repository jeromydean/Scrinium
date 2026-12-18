# Local dev stack (Podman or Docker)

Everything Scrinium needs to run locally, in containers. The API and Worker run on your machine with `dotnet run` (or your IDE) and talk to these services.

## Quick start

```powershell
.\docker\up.ps1      # start everything and wait until it is healthy
.\docker\down.ps1    # stop (data is kept)
```

`up.ps1` does all the setup:

1. Creates `.env` from `.env.example` on first run (dev-only defaults; `.env` is gitignored).
2. Starts the containers and waits for every health check.
3. Stores the dev connection string in the API and Worker **user-secrets** (outside the repo). Skip this with `-SkipUserSecrets`.
4. Prints the URLs below.

Podman is used when installed, otherwise Docker. On Windows/macOS, if Podman can't connect: `podman machine start`.

## Services

| Service | URL (from your machine) | From other containers | Credentials (`.env`) |
|---|---|---|---|
| pgAdmin | http://localhost:5050 | – | No login (desktop mode). Server **Scrinium (dev)** is preconfigured and connects without a password prompt. |
| PostgreSQL | `localhost:5432` | `postgres:5432` | `scrinium` / `scrinium-dev-only`. Databases: `scrinium` (app), `keycloak`. |
| Solr | http://localhost:8983/solr/ | `http://solr:8983/solr/` | none. Core `scrinium`. |
| SeaweedFS filer | http://localhost:8888/ | `http://seaweedfs:8888/` | none. Master UI: http://localhost:9333 |
| Keycloak | http://localhost:8180/admin | `http://keycloak:8080` | `admin` / `scrinium-dev-only` |

App settings already match: `Search:Solr:BaseUrl` = `http://localhost:8983/solr/scrinium/`, `Storage:SeaweedFS:BaseUrl` = `http://localhost:8888/`.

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

Checks the whole path: upload through the API, outbox, Worker, Solr index and its access filter.

```powershell
.\docker\up.ps1
dotnet dotnet-ef database update --project src/Scrinium.Infrastructure --startup-project src/Scrinium.API --connection 'Host=localhost;Port=5432;Database=scrinium;Username=scrinium;Password=scrinium-dev-only'
dotnet run --project src\Scrinium.API --launch-profile http   # terminal 2
dotnet run --project src\Scrinium.Worker                       # terminal 3
.\docker\e2e-smoke.ps1                                         # -User devadmin, -ApiUrl, -TimeoutSeconds
.\docker\ui-live-check.ps1                                     # the desktop window against the API; -Only <check>, -Output <dir>
```

It uploads a unique PDF as `devuser` (so de-duplication never reuses an earlier file), waits for the Worker, then checks that Solr returns every sheet of the new bundle for the user's tokens and none for an unrelated token, and that the outbox has no unprocessed messages. Exit code 0 means every check passed.

## Data

All data lives in named volumes (`scrinium_postgres-data`, `scrinium_pgadmin-data`, `scrinium_solr-data`, `scrinium_seaweedfs-data`). `.\docker\down.ps1 -Volumes` deletes all of it.

Postgres must use a named volume on Windows: `initdb` cannot `chmod` an NTFS bind mount.

**After a Postgres major-version bump** (e.g. 17 -> 19 in `docker-compose.yml`), the new server can't read the old data files. Wipe once with `.\docker\down.ps1 -Volumes`, then run `.\docker\up.ps1` and the EF migrations again. Keycloak re-imports the dev realm; Solr and SeaweedFS are wiped too, which keeps them consistent with the empty database.

## Troubleshooting

- **Ports refused from Windows, but `podman ps` shows them published.** The Podman machine is *rootful*. Rootful Podman publishes ports with firewall rules only (nothing listens in the VM), and WSL forwards only listening sockets to Windows. Rootless Podman (the default) runs a real listener, which WSL forwards. Switch the machine to rootless once:

  ```powershell
  podman machine stop
  podman machine set --rootful=false
  podman machine start
  podman system connection default podman-machine-default
  ```

  Both steps matter: `podman compose` talks to the machine's Docker API socket, which follows `--rootful`, not the default connection. Images and volumes live in a separate store per mode, so the next `up.ps1` downloads the images again. User-mode networking (`--user-mode-networking`) alone does **not** fix this.

- **Worker logs an error every poll and indexes nothing; the Solr field has the wrong definition.** The Solr core has fields that schemaless mode guessed (e.g. `root_id` as `text_general`) before the Worker could add the explicit ones, and Solr can't retype a field that holds documents. Either wipe everything with `.\docker\down.ps1 -Volumes`, or clear just Solr: delete all documents (`{"delete":{"query":"*:*"}}` to `/solr/scrinium/update?commit=true`), then through `/solr/scrinium/schema` delete the `*_str` copy fields of the sheet fields (`delete-copy-field`) and the fields themselves (`delete-field`). Restart the Worker, then re-index by setting `"ProcessedAt" = NULL` on the `OutboxMessages` rows.
- **Low memory.** Solr and Keycloak heaps are capped (384 MB / 512 MB) for a 2 GB Podman machine. If containers get killed, raise the machine's memory: `podman machine set --memory 4096` (while stopped).
- **pgAdmin server login fails after changing `POSTGRES_USER`.** Update `Username` in [`pgadmin/servers.json`](pgadmin/servers.json) to match, then `.\docker\down.ps1` and `.\docker\up.ps1`.

## Files

| File | Purpose |
|---|---|
| `../docker-compose.yml` | Service definitions |
| `../.env.example` | Dev-only defaults, copied to `.env` |
| `DevStack.ps1` | Shared helpers: Podman/Docker detection, `.env` handling |
| `up.ps1` / `down.ps1` | Start (with user-secrets) / stop (`-Volumes` wipes data) |
| `get-dev-token.ps1` | Dev access token from Keycloak |
| `e2e-smoke.ps1` | End-to-end smoke test (upload -> Worker -> Solr access filter, outbox drained) |
| `ui-live-check.ps1` | UI live check (TEST-4): uploads a document, then drives the real desktop window headless against the API (clicks, keys, screenshots). Same prerequisites as `e2e-smoke.ps1` |
| `postgres/init/` | First-start SQL (creates the `keycloak` database) |
| `pgadmin/servers.json` | Preconfigured pgAdmin server |
| `keycloak/import/` | Realm, roles, users, clients |
