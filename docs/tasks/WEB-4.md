# WEB-4: The web host (sign-in, sessions, API proxy)

**PLAN item:** Backlog §6 "Later": WEB-4, fourth slice of [LATER-3](LATER-3.md). **Blocked by:** WEB-3, and the user's approval of its packages (LATER-3, "Decide first"). **Status:** draft, for the user's review. Written 2026-12-24.

**Goal:** `Scrinium.Web` signs a person in with Keycloak, keeps the tokens on the server, and passes the browser's `/api` calls to the API. Until WEB-5 it serves a placeholder page.

**Start with** `git apply docs/tasks/web/WEB-4.patch` (see LATER-3, "The code is supplied"). It holds the project, its tests, the Keycloak client and the dev setup.

## What it does

| Address | Answer |
|---|---|
| `GET /bff/login` | Starts sign-in (authorization code with PKCE); ends at `/` |
| `GET /bff/logout` | Ends the host's session and Keycloak's; ends at `/`. 400 when another site started it (`Sec-Fetch-Site`) |
| `GET /bff/session` | `signedIn`, `user`, `endsAt`, `hidePlanned`. Never a token |
| `POST /bff/renew` | Renews now: 204, 401 (session over) or 503 (Keycloak not reachable) |
| `/api/*` | Passed to the API with the session's access token |
| `/viewer/*` | `viewer.html`, `viewer.js` and pdf.js |
| `/notices`, `/notices/text?path=` | The license texts for the About dialog; only listed files |

**Sessions**

- The cookie `__Host-scrinium` is HttpOnly, Secure and SameSite=Lax and holds only a random key. Tickets and tokens are in `SessionStore`, in memory.
- `SlidingExpiration` stays off: it would write an old ticket with used tokens over a renewed one.
- `SessionTokens` renews a token with less than 30 seconds left. All waiting calls share one renewal, because refresh tokens rotate and using one twice ends the session. **A renewal isn't cancelled when its caller goes away**, or the new refresh token would be lost.
- Keycloak refusing (400) ends the session. Any other failure answers 503 and keeps it.
- A failed or stale sign-in goes back to `/` instead of an error page.

**Protection**

- `/api/*` and `/bff/renew` need the header `X-Scrinium-Client: web`. Another site can't send it without CORS, which the host doesn't allow.
- The proxy removes `Cookie`, `Authorization` and `X-Forwarded-For` from the browser's request and sets its own.
- The policy has no `unsafe-inline` or `unsafe-eval` for scripts. It allows `wasm-unsafe-eval` and, from WEB-5 on, the hash of the page's import map. `/viewer/*` has its own policy inside `viewer.html`.

**Size limit:** the host lifts Kestrel's 30 MB limit for proxied calls. The API's own limit decides.

## Dev setup (in the patch)

- `docker/keycloak/import/scrinium-realm.json`: confidential client `scrinium-web`. **Reset the dev stack** (`.\docker\down.ps1 -Volumes`, then `.\docker\up.ps1`).
- `.env.example`: `SCRINIUM_WEB_CLIENT_SECRET`, a dev-only value. An existing `.env` needs the line too; `up.ps1` says so.
- `docker/up.ps1` stores it as the user-secret `Web:ClientSecret`.
- `dotnet run --project src/Scrinium.Web --launch-profile http` listens on http://localhost:5280.

## Also change

- `docker/README.md`: the host's address, how to run it, and the new secret. `README.md`: the project row.
- `docs/ARCHITECTURE.md`: the web host's design, in the decisions table.
- `AGENTS.md`: the three approved packages.
- `third-party/README.md`: a section "Shipped with Scrinium.Web" with YARP (`yarp.txt`, in the patch), the ASP.NET Core package, `Microsoft.IdentityModel.*` and `Microsoft.Bcl.Cryptography` (their texts are there already), and `Scrinium.Web` in the list of programs we distribute.

## Done when

- Tests in `tests/Scrinium.Web.Tests`: 24 parallel callers renew once; 400 ends the session and 500 keeps it; a session ends when the provider says, or with the cookie when the provider names no end; calls without the header get 400; unlisted notices get 404; the policy allows no unsafe scripts.
- Run it against the dev stack, sign in as `user` in a browser and check:
  - `/bff/session` names the user, and no token appears in any answer or in the browser's storage.
  - In the browser's console, `await (await fetch('/api/me', { headers: { 'X-Scrinium-Client': 'web' } })).status` is 200. Without the header it is 400.
  - After signing out, the same call is 401.
- Definition of done in AGENTS.md passes. Container tests aren't needed.

## Watch out

- The audit log records the host's address unless the API trusts the host: `Network:KnownProxies` in the API must list it. In development leave it empty.
- Only one instance may run, and a restart ends all sessions (WEB-7).

## Out of scope

The browser app, a shared session store, TLS setup and proxies in front, a container image, `SEC-12`.

## Decided during build

_Filled in by the implementing session._
