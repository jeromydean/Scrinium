# UI-4: Sign-in to the desktop client through Keycloak

**PLAN item:** Roadmap §1 "Desktop client (first usable version)", UI-4. **Status:** done 2026-12-17 (verified live by the user on Windows; see docs/HISTORY.md). Package approved by the user 2026-12-17. Revised 2026-12-17: sign-in now runs in the app's own web dialog from `Avalonia.Controls.WebView`, not in the system browser.

**Goal:** A user clicks "Sign in" in the desktop client and signs in to Keycloak in a web dialog the app opens; no external browser is involved. Back in the app, every API call carries their access token, so the status line changes from "sign-in required" to "reachable". "Sign out" forgets the token, and the next sign-in asks for a password again.

**Decisions already made (don't revisit):**
- **Use `Avalonia.Controls.WebView` 12.1.2 (MIT, the latest).** Add it to `Scrinium.Desktop` only. This moves the package forward from UI-3, which then reuses it. Its sign-in support is the user's own contribution (upstream PR #18, since changed by the maintainers). Write against the API of the released 12.1.2 package (below), not the PR.
- **What the package does (read from 12.1.2's source at commit `3df9183`):**
  - `WebAuthenticationBroker.AuthenticateAsync(TopLevel, WebAuthenticatorOptions)` opens a `NativeWebDialog` (`WebAuthenticatorMode.NativeWebDialog`) on Windows (WebView2) and Linux (WebKitGTK), which is what `Auto` picks there.
  - It watches the dialog's navigations. When one goes to the redirect URI, it cancels that navigation and returns the URL as a `WebAuthenticationResult` (`Code`, `State`, `Error`, `ErrorDescription`). A navigation counts as the redirect when its scheme, host and path match; the port and query don't matter.
  - Nothing has to listen on the redirect URI, and no external browser opens.
  - When the user closes the dialog, it throws `OperationCanceledException`.
  - It takes no `CancellationToken` and has no time limit in dialog mode.
  - `NonPersistent = true` gives each sign-in a fresh, private session (InPrivate WebView2, ephemeral WebKitGTK).
- **Use the package's OAuth code; don't hand-write any protocol code:**
  - `AuthorizationCodePkceSession.CreateAsync(issuer, clientId, redirectUri, scope, httpClient: ..., cancellationToken: ...)` reads the discovery document. It tries RFC 8414 first and falls back to OpenID discovery, which Keycloak publishes under the realm. It checks that the document's issuer is the one requested and builds the authorize URL with PKCE `S256` and a random `state`.
  - `session.ExchangeCodeAsync(result, httpClient: ..., cancellationToken: ...)` checks `state` first, then `error`, then the code. It returns an `OAuth2TokenResponse` (`AccessToken`, `ExpiresIn`, `IdToken`, ...).
  - It accepts plain `http` only on loopback, so `http://localhost:8180` works in dev; other servers need `https`.
  - Its failures are `InvalidOperationException` (metadata, state, OAuth error, no code) and `HttpRequestException`.
  - Pass an `HttpClient` from `IHttpClientFactory` (named client `"oidc"`, without the bearer handler) to both calls. Never let the package use its own shared client.
- **Browser options:** `Mode = WebAuthenticatorMode.NativeWebDialog` and `NonPersistent = true`, both set explicitly so they don't depend on `Auto`. Because the session isn't persistent, "Sign out" really signs out and switching between `devuser` and `devadmin` works, without calling Keycloak's end-session endpoint.
- **Keycloak client:** the existing public client `scrinium-desktop` (`docker/keycloak/import/scrinium-realm.json`). Its redirect URIs `http://127.0.0.1/*` and `http://localhost/*` already allow the fixed redirect URI `http://127.0.0.1/signin-callback`. It enforces `S256` and maps the `scrinium-api` audience, `role` and `department`. Don't change the realm. Scope: `openid profile`.
- **This departs from RFC 8252** ("native apps must not use embedded user-agents"). The user accepted that because Scrinium is a first-party app signing in to its own Keycloak. Record it as a decision row in `docs/ARCHITECTURE.md`. Mention `WebAuthenticatorMode.Browser` there as the fallback if an identity provider ever rejects embedded web views.
- **Where the code lives:**
  - `Scrinium.Client` must keep its "no Avalonia" rule, and the package depends on Avalonia, so the client gets one small seam: `ISignInFlow`, with `Task<SignInResult> SignInAsync(CancellationToken)`. `SignInResult` is a record with `AccessToken`, `ExpiresIn` (`TimeSpan?`) and `IdToken` (`string?`). The flow throws `SignInException` for every failure and `OperationCanceledException` when the user closes the dialog or the caller cancels.
  - `Scrinium.Desktop` implements it as `WebViewSignInFlow`, a thin adapter: `CreateAsync` → `AuthenticateAsync` → `ExchangeCodeAsync` → `SignInResult`. It finds the `TopLevel` at call time from `IClassicDesktopStyleApplicationLifetime.MainWindow`.
  - Its error mapping is a pure `static` method that the tests cover. Each failure gets one fixed English sentence:
    - `HttpRequestException` → "Keycloak can't be reached."
    - `InvalidOperationException` → "Sign-in failed: <message>." The message carries the OAuth error, e.g. `access_denied`.
    - `PlatformNotSupportedException`, or a WebView2/WebKitGTK start failure → "The sign-in window can't be opened."
  - `OperationCanceledException` passes through unchanged.
- **Settings:** `ScriniumClientOptions` gains:
  - `Authority` (`Uri`, default `http://localhost:8180/realms/scrinium`, the same as the API's `Authentication:Jwt:Authority`; use exactly `localhost`, because the issuer check compares strings).
  - `ClientId` (default `scrinium-desktop`).
  - `RedirectUri` (default `http://127.0.0.1/signin-callback`).

  `ClientArguments` gains `--authority <url>`, with the same rules as `--api-url`. `Parse` now returns a `ClientSettings` record (`ApiBaseUrl`, `Authority`); update `Program.cs` and `AddScriniumClient` to match. No configuration files.
- **Tokens stay in memory only:**
  - `ITokenStore` / `InMemoryTokenStore` holds the access token, its expiry (`TimeProvider` now + `ExpiresIn`) and the display name.
  - An expired token counts as gone. If `ExpiresIn` is missing, the token is kept until sign-out (Keycloak always sends it).
  - No refresh token use and no saving to disk.
- **Display name:** `preferred_username` from the ID token's payload (base64url JSON), read by a pure `IdTokenClaims.ReadPreferredUsername`. The package doesn't validate the ID token, and neither do we. Use it only to show a name, never to decide access; the API validates the access token. If it is missing, show "signed in".
- **Orchestration:** `IAuthenticationService` / `AuthenticationService` in `Scrinium.Client`:
  - `SignInAsync(CancellationToken)` calls `ISignInFlow`, then stores the token and the name, then raises `SignedInChanged`.
  - `SignOut()` clears the store and raises `SignedInChanged`.
  - `CurrentUser` is the display name, or null.
- **Token on every API call:** `BearerTokenHandler : DelegatingHandler` adds `Authorization: Bearer <token>` when the store holds an unexpired token, and nothing otherwise. Add it only to the `IScriniumApiClient` HttpClient. `ProbeAsync` doesn't change.
- **View model and window:**
  - `MainWindowViewModel` gains:
    - `SignInCommand`: async. The toolkit's no-concurrent-execution default keeps a second dialog from opening. After sign-in it runs `CheckApiCommand` again.
    - `SignOutCommand`: forgets the session, then checks the API again.
    - `IsSignedIn`, `IsSigningIn`, `SignedInAs`.
    - `SignInError`: cleared when a new sign-in starts. Closing the dialog is not an error and leaves it null.
  - There is no "Cancel" button. The broker can't be cancelled from outside, so closing the dialog is how to cancel.
  - The top bar shows, depending on the state:
    - Signed out: `SignInButton`.
    - Signing in: "Signing in..." (`SigningInText`) with `SignInButton` disabled.
    - Signed in: `SignedInText` ("Signed in as devuser") and `SignOutButton`.
    - After a failed sign-in: `SignInErrorText`.
  - No other layout changes.

**Done when:**
- `InMemoryTokenStore`: a token is returned before its expiry and not after it (`FakeTimeProvider`); without `ExpiresIn` it is kept; `Clear` removes it.
- `BearerTokenHandler`: the header is set with a valid token and absent with none or an expired one (`RecordingHttpMessageHandler` as the inner handler).
- `IdTokenClaims.ReadPreferredUsername`: reads the claim, returns null when it is missing, and returns null for a malformed or null token (it doesn't throw).
- `AuthenticationService` (Moq `ISignInFlow`, `FakeTimeProvider`):
  - A successful sign-in stores the token, expiry and name and raises `SignedInChanged`.
  - A `SignInException` stores nothing and is rethrown.
  - `OperationCanceledException` is rethrown and stores nothing.
  - `SignOut` clears the store.
- `WebViewSignInFlow`'s error mapping: each exception type gives its sentence, and `OperationCanceledException` passes through. Tested in `Scrinium.Desktop.Tests`, as a pure method with no dialog.
- `ClientArguments.Parse`: the defaults, `--authority`, both options together, and the error cases for `--authority`.
- `MainWindowViewModelTests` (Moq `IAuthenticationService`):
  - A successful sign-in sets `IsSignedIn` and `SignedInAs` and checks the API again.
  - A failure sets `SignInError`.
  - Cancelling (closing the dialog) leaves `SignInError` null.
  - `IsSigningIn` is true while sign-in is pending and false after it.
  - Sign-out clears the state and checks the API again.
- `MainWindowTests` (headless, real clicks, `ISignInFlow`/`IAuthenticationService` mocked; the dialog can't run headless):
  - Signed out: `SignInButton` is shown.
  - Clicking it with a pending sign-in (`TaskCompletionSource`) shows `SigningInText` and disables the button.
  - When the sign-in completes, `SignedInText` reads "Signed in as devuser" and `SignOutButton` is shown.
  - A failure shows `SignInErrorText`.
  - `Screenshot_SignedIn_SavesPng` writes `screenshots/main-window-signed-in.png`. The agent opens it and describes it.
- **Live check (Windows):** with the dev stack and API running, `dotnet run --project src/Scrinium.Desktop` and click "Sign in". A dialog named "Authentication" shows Keycloak's login page and no browser opens. After signing in as `devuser` / `devpass`, the dialog closes and the window shows "Signed in as devuser" and "API reachable". "Sign out" brings back "sign-in required". "Sign in" again asks for the password, and signing in as `devadmin` works. Closing the dialog shows no error. The agent may start the app, but the user signs in and confirms by eye. Until then the PLAN item stays `(implemented, unverified)`. Linux (WebKitGTK 4.1) is checked in UI-3.
- `docs/ARCHITECTURE.md` gets:
  - A sentence on sign-in in the client paragraph.
  - The decision row described above.
  - A note that the package now arrives in UI-4.

  `docker/README.md` says the desktop client uses `scrinium-desktop` through an in-app web dialog. Add the PLAN.md follow-ups listed under Out of scope.
- Definition of done in AGENTS.md passes. If the package's analyzers or the WebView2 native assets cause build warnings, stop and ask; don't suppress anything.

**Files:**
- `src/Scrinium.Client/Authentication/` (new): `ISignInFlow.cs`, `SignInResult.cs`, `SignInException.cs`, `IdTokenClaims.cs`, `ITokenStore.cs`, `InMemoryTokenStore.cs`, `BearerTokenHandler.cs`, `IAuthenticationService.cs`, `AuthenticationService.cs`.
- `src/Scrinium.Client/`: `ScriniumClientOptions.cs`, `ClientArguments.cs`, new `ClientSettings.cs`, `ClientServiceCollectionExtensions.cs`, `ViewModels/MainWindowViewModel.cs`.
- `src/Scrinium.Desktop/`: new `Authentication/WebViewSignInFlow.cs`, `Program.cs` (register the flow, the `"oidc"` HttpClient and `TimeProvider.System`), `Views/MainWindow.axaml`, and `Scrinium.Desktop.csproj` (the package).
- `tests/Scrinium.Client.Tests/`: a test file per new class, plus updated `ClientArgumentsTests` and `MainWindowViewModelTests`. Add `Microsoft.Extensions.TimeProvider.Testing` (pre-approved).
- `tests/Scrinium.Desktop.Tests/`: `MainWindowTests.cs`, new `WebViewSignInFlowTests.cs`.
- `docs/ARCHITECTURE.md`, `docker/README.md`, `PLAN.md`.
- Copy the shapes of `MainWindowViewModelTests` (Moq) and `SolrSearchServiceTests` (`RecordingHttpMessageHandler`).

**Out of scope:**
- Refresh tokens and silent renewal.
- Keeping the session across restarts.
- Keycloak's end-session endpoint. It isn't needed with `NonPersistent`.
- Validating the ID token.
- `WebAuthenticatorMode.Browser`, the system-browser fallback.
- Using `NativeWebView` for pages (UI-3).
- Any change to the realm, the API or `get-dev-token.ps1`.
- The search and upload UI (UI-2), and the WASM sign-in (LATER-3; the package's `System` mode there uses a browser popup).

New PLAN.md follow-ups once UI-4 is finished:
- Refresh and persisted sessions.

**Packages:**
- `Avalonia.Controls.WebView` **12.1.2** (MIT) in `Scrinium.Desktop`. **Approved by the user 2026-12-17.** It depends on `Avalonia` >= 12.0.0, so it works with the 12.2.2 already in use.
- `Microsoft.Extensions.TimeProvider.Testing` `10.*` in `Scrinium.Client.Tests` (pre-approved).