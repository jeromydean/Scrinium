# UI-6: Renew the desktop session with the refresh token

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", UI-6. **Status:** done 2026-12-18 (see docs/HISTORY.md; marked done by the user without the manual dialog check). Reviewed by the user 2026-12-18; their answers are under **Decisions from review** at the end.

**Goal:** A signed-in desktop user can keep working past the access token's lifetime: before an API call, the client renews a token that has expired or is about to, using the refresh token from sign-in, without a dialog. When Keycloak refuses the renewal (session idle too long, revoked, or at its maximum lifespan), the client forgets the session and asks the user to sign in again. "Sign out" also ends the session at Keycloak.

**What exists (read before writing code):**
- UI-4 keeps the access token in memory only (`InMemoryTokenStore`, `TokenSession`). An expired token counts as gone, and `BearerTokenHandler` then sends no token.
- `Avalonia.Controls.WebView` 12.1.2 has **no public refresh call**. Its public OAuth types are only `AuthorizationCodePkceSession` (`CreateAsync`, `Create`, `IsCallbackFor`, `ExchangeCodeAsync`) and `OAuth2TokenResponse` (`AccessToken`, `TokenType`, `ExpiresIn`, `RefreshToken`, `IdToken`, `Scope`). Its metadata client, which knows `TokenEndpoint`, is internal. So renewal needs a small token-endpoint client of our own (below). It is still the only protocol code we write; sign-in itself stays in the package.
- The realm sets `accessTokenLifespan: 3600` and nothing else about sessions, so Keycloak's defaults apply: SSO session idle 30 minutes, maximum 10 hours. A refresh token is valid only until the session's idle timeout, so **with today's realm a refresh token dies 30 minutes before the access token does**. Renewal near expiry would always fail. This task sets the lifetimes explicitly (see **Decisions from review**).

**Decisions already made (don't revisit):**
- **Renew on demand, not on a timer.** `BearerTokenHandler` asks for a token before each request. If the access token expires within `RenewalMargin` (60 seconds), it is renewed first. Without a timer, renewal after sleep or hibernation works too (timers don't fire during sleep), and the earlier note that `FakeTimeProvider.AutoAdvanceAmount` doesn't fire `Task.Delay` doesn't matter. An idle app makes no calls, so Keycloak's idle timeout decides how long an unused session lasts. That is the intended meaning of "idle".
- **Only one renewal at a time.** The thumbnail strip downloads 4 at a time, so concurrent requests must share one renewal. Use a `SemaphoreSlim`, and check the token again once the semaphore is held.
- **No retry after a 401.** An upload's body can't be sent twice. A 401 keeps today's behaviour: the API status becomes "sign-in required".
- **Failures:**
  - **The token endpoint answers 400 or 401 with an OAuth `error`** (Keycloak sends `invalid_grant`): the session has ended. Clear the store, raise `SignedInChanged` and `SessionEnded`, and send the request without a token.
  - **Network failure, timeout or 5xx:** transient. Keep the session. Send the old access token while it is unexpired, and no token after that. The next request tries again. Log each failure with a `[LoggerMessage]` method: Warning level, the status or exception type only, **never a token**.
  - **Keycloak rotates refresh tokens.** Store the new one when the response has it, and keep the old one otherwise.
- **Sign-out revokes.** `SignOut` clears the store at once, raises `SignedInChanged`, then makes a best-effort RFC 7009 call to the discovery document's `revocation_endpoint` (`token`, `token_type_hint=refresh_token`, `client_id`). In Keycloak this ends the user session. Failures are logged and ignored. Sign-out never waits for the network before updating the UI. `SignOut()` becomes `SignOutAsync(CancellationToken)`.
- **Discovery:** `OidcTokenClient` reads `token_endpoint`, `revocation_endpoint` and `issuer` from `<authority>/.well-known/openid-configuration`, built as a relative `Uri` on `BaseAddress.Create(authority)`, not by joining strings. It caches the result after the first success. It rejects a document whose `issuer` isn't exactly `Authority` (trailing slash ignored), as the package does at sign-in. It accepts plain `http` only for loopback authorities, like the package. Requests use `FormUrlEncodedContent` and responses `JsonSerializer` with records, not hand-built strings.
- **Where the code lives:** all of it in `Scrinium.Client` (plain HTTP, no Avalonia):
  - `ITokenClient` / `OidcTokenClient`: `RefreshAsync(refreshToken, ct)` returns a `TokenRefreshResult`, which is one of `Renewed(SignInResult)`, `SessionEnded` and `Unavailable(reason)`. `RevokeAsync(refreshToken, ct)` makes the revocation call. It uses the named `HttpClient` `"oidc"` (no bearer handler), and that registration moves from `Scrinium.Desktop/Program.cs` into `AddScriniumClient`. `WebViewSignInFlow.HttpClientName` keeps pointing at the same name.
  - `IAccessTokenSource` (one method, `Task<string?> GetAccessTokenAsync(CancellationToken)`) is implemented by `AuthenticationService`. `BearerTokenHandler` depends on it instead of `ITokenStore`.
- **Data changes:**
  - `SignInResult` gains `string? RefreshToken`. `WebViewSignInFlow.ToResult` copies `OAuth2TokenResponse.RefreshToken`.
  - `TokenSession` gains `string? RefreshToken`.
  - `InMemoryTokenStore.Current` returns a session whose access token has expired if the session has a refresh token, because it can still be renewed. A session without a refresh token behaves as today. This changes UI-4's test "not returned after expiry" on purpose: it stays as written for a session without a refresh token, and a new test covers the expired session that has one.
  - `IAuthenticationService.IsSignedIn` is "a session exists".
- **View model:** `MainWindowViewModel` subscribes to `SessionEnded`. It captures `SynchronizationContext.Current` in its constructor and posts the handler there, because the event can come from an HTTP thread. In tests the context is null and the handler runs directly. The handler runs `RefreshSignedIn()`, sets `SignInError` to "Your session has ended. Sign in again.", and checks the API again. No layout changes: the existing `SignInErrorText` and `SignInButton` show it.
- **Scope stays `openid profile`.** No `offline_access`.
- **Dev realm lifetimes** (`docker/keycloak/import/scrinium-realm.json`): keep `accessTokenLifespan: 3600` and add `ssoSessionIdleTimeout: 7200` (2 h) and `ssoSessionMaxLifespan: 36000` (10 h). A user who makes no API call for 2 hours signs in again, and every user signs in again after 10 hours. The realm must be re-imported for this to apply: find out how `up.ps1` imports it (whether an existing realm is kept) and write the steps in `docker/README.md`.

**Done when:**
- `OidcTokenClient` (`RecordingHttpMessageHandler`, no network):
  - Discovery: reads both endpoints and caches them (one discovery request for two refreshes). Rejects a wrong `issuer` and a non-loopback `http` authority.
  - Refresh: posts `grant_type=refresh_token`, `client_id` and `refresh_token` as a form. Maps a 200 to `Renewed`, keeping `expires_in`, a rotated `refresh_token` and `id_token`.
  - Maps 400 `invalid_grant` to `SessionEnded`, and maps 503, `HttpRequestException` and a timeout to `Unavailable`.
  - Revoke: posts `token`, `token_type_hint` and `client_id` to the revocation endpoint.
- `InMemoryTokenStore` (`FakeTimeProvider`):
  - The existing expiry test still passes for a session without a refresh token.
  - An expired session with a refresh token is still returned.
- `AuthenticationService.GetAccessTokenAsync` (Moq `ITokenClient`, `FakeTimeProvider`):
  - A fresh token is returned without a refresh call.
  - A token within 60 seconds of expiry is renewed, and the new token, expiry and rotated refresh token are stored.
  - Without a rotated token, the old refresh token is kept.
  - `SessionEnded` clears the store, raises `SignedInChanged` and `SessionEnded`, and returns null.
  - `Unavailable` keeps the session: it returns the old token while that is unexpired, and null after.
  - Two concurrent calls make one refresh call (a `TaskCompletionSource` holds the first).
  - With no refresh token, an expired session returns null and makes no call.
- `AuthenticationService.SignOutAsync`: the store is cleared and `SignedInChanged` raised before `RevokeAsync` completes. A failing `RevokeAsync` doesn't throw. Without a refresh token, no revoke call is made.
- `BearerTokenHandler`: sets the header from `IAccessTokenSource`, and sends none when it returns null. Update the existing tests to the new dependency without weakening their assertions.
- `WebViewSignInFlow.ToResult`: copies `RefreshToken` (`Scrinium.Desktop.Tests`).
- `MainWindowViewModelTests`: `SessionEnded` sets `IsSignedIn` false and `SignInError` to the sentence, and checks the API again. Sign-out calls `SignOutAsync`.
- **Live check (real Keycloak):** a new `SessionRenewalCheck` (`-Only renewal`), registered in `Program.Checks`.
  - `docker/get-dev-token.ps1` gains `-Raw`, which outputs the whole token response.
  - `ui-live-check.ps1` then also passes the refresh token in `SCRINIUM_LIVE_REFRESH_TOKEN`.
  - The live check registers the real authority and `ClientId = scrinium-dev`. That is the client that issued the token, and a refresh must use the same client. `TokenSignInFlow` reports `ExpiresIn` = 30 seconds and the refresh token, so the first API call has to renew.
  - The check passes when a search returns the upload **and** the stored access token differs from the one the run started with.
  - The other checks keep passing. The agent runs the full live check and looks at the screenshots.
- **Not verifiable by the agent:** the real sign-in dialog returning a refresh token on Windows. The agent may start the app. The user signs in, and the user also confirms that "Sign out" ends the session in Keycloak's admin console (Sessions tab) if they want. Until then the PLAN item stays `(implemented, unverified)`.
- Docs:
  - `docs/ARCHITECTURE.md`: the client paragraph's "the access token stays in memory" sentence describes renewal on demand and revocation at sign-out. Add a decision row for "renew on demand, no timer, no 401 retry" and the dev realm's session lifetimes.
  - `docker/README.md`: mention the session lifetimes.
  - `PLAN.md`: add the follow-ups below.
- Definition of done in AGENTS.md passes.

**Files** (more than the usual 5; the token client is the only new logic):
- `src/Scrinium.Client/Authentication/`:
  - New: `ITokenClient.cs`, `OidcTokenClient.cs`, `TokenRefreshResult.cs`, `IAccessTokenSource.cs`, and the private JSON records inside `OidcTokenClient.cs` or in their own files.
  - Changed: `SignInResult.cs`, `TokenSession.cs`, `InMemoryTokenStore.cs`, `IAuthenticationService.cs`, `AuthenticationService.cs` (becomes `partial` for logging), `BearerTokenHandler.cs`.
- `src/Scrinium.Client/ClientServiceCollectionExtensions.cs` (the `"oidc"` client, `ITokenClient`, `IAccessTokenSource`), `ViewModels/MainWindowViewModel.cs`.
- `src/Scrinium.Desktop/Program.cs` (drop the moved registration), `Authentication/WebViewSignInFlow.cs` (`ToResult`).
- `src/Scrinium.Desktop.LiveCheck/`: `TokenSignInFlow.cs`, `LiveCheckOptions.cs`, `Program.cs`, new `Checks/SessionRenewalCheck.cs`. Also `docker/get-dev-token.ps1` and `docker/ui-live-check.ps1`.
- `docker/keycloak/import/scrinium-realm.json` (session lifetimes).
- Tests:
  - `tests/Scrinium.Client.Tests/`: new `OidcTokenClientTests.cs`, and updated `AuthenticationServiceTests`, `InMemoryTokenStoreTests`, `BearerTokenHandlerTests` and `MainWindowViewModelTests`.
  - `tests/Scrinium.Desktop.Tests/WebViewSignInFlowTests.cs`.
  - `tests/Scrinium.Desktop.LiveCheck.Tests/` for the option parsing.
- Copy `SolrSearchService` / `SolrSearchServiceTests` for the HTTP client and its tests, and `MainWindowViewModelTests` for Moq.

**Out of scope:**
- Keeping the session across restarts (DPAPI / libsecret). It becomes the new item UI-8, a maybe that the user decides on once everything else is built.
- `offline_access` / offline tokens.
- Retrying a request after a 401.
- Validating the ID token.
- Keycloak's browser end-session endpoint (not needed with `NonPersistent`).
- The WASM client.
- API changes.
- No new packages.

New PLAN.md follow-ups:
- **UI-8** *(maybe; decide after everything else is built)* Keep the desktop session across restarts. Needs a package decision (`System.Security.Cryptography.ProtectedData` for DPAPI, not pre-approved; libsecret on Linux) and a choice between storing the normal refresh token, which lives only as long as the Keycloak session, and `offline_access` tokens, which last for weeks.

**Decisions from review (user, 2026-12-18):**
1. Persistence across restarts is not part of UI-6. It goes into PLAN.md as UI-8, marked as a maybe to decide once everything else is built.
2. Dev realm lifetimes: option A, the recommendation (1 h access token, 2 h idle, 10 h maximum), as written under Decisions already made.
3. Sign-out revokes the refresh token at Keycloak, best effort, as written under Decisions already made.