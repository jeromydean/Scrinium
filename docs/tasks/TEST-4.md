# TEST-4: Automated live check of the desktop client against the running stack

**PLAN item:** new (requested by the user, 2026-12-18, after UI-1's live check was automated). **Status:** approved by the user in chat: "I would love if future UI changes could be automated like this"; the `Avalonia.Headless` package is approved.

**Goal:** An agent can verify a desktop UI change end to end without the user: one command uploads a fresh document through the running API, drives the real `MainWindow` (headless, real input) against it, checks what the user would check, saves screenshots, and exits 0 or 1. New UI items add a check to it.

**Decisions already made (don't revisit):**
- **A console tool, not a test project:** `src/Scrinium.Desktop.LiveCheck` (in `Scrinium.slnx`, so it is built and analyzed). `dotnet test` must not depend on the stack, so the live run is never part of the test suite. Pure parts are unit-tested in `tests/Scrinium.Desktop.LiveCheck.Tests`.
- **Headless without xUnit:** `Avalonia.Headless` 12.2.2 (`HeadlessUnitTestSession.StartNew`, `Dispatch`), Skia drawing on, the real `App`.
- **Real composition:** `AddScriniumClient` (real `ScriniumApiClient`, `BearerTokenHandler`, view models). Only `ISignInFlow` is replaced, by one that hands over an access token from the `SCRINIUM_LIVE_TOKEN` environment variable; there is no file picker.
- **No credentials in code.** `docker/ui-live-check.ps1` gets a dev token with `get-dev-token.ps1` and runs the tool (dev defaults are allowed in `docker/`).
- **Fixture:** the tool uploads a unique synthetic PDF with `IScriniumApiClient.UploadAsync` and waits (up to 60 s) until search finds both sheets the mock splitter makes, so the Worker must be running.
- **Checks** implement `ILiveCheck` (`Name`, `RunAsync(LiveSession, CancellationToken)`) in `Checks/`, one per UI behavior, and fail with `LiveCheckFailedException`. First checks: `search-and-open` (UI-2/UI-3) and `thumbnails` (UI-1). `--only <name>` runs one.
- **Output:** `PASS`/`FAIL` per check like `e2e-smoke.ps1`, screenshots in `--output` (default: `screenshots/` next to the tool), exit 0 when all pass, 1 when any fails, 2 for bad arguments or a missing token.
- The page drawing inside WebView2 is out of reach headless (`PdfPageView.WebViewFactory = () => null`); checks read `CurrentPdf` instead.

**Done when:**
- `LiveCheckOptionsTests`, `LiveCheckRunnerTests`, `LiveCheckReportTests`, `TokenSignInFlowTests`, `PixelProbeTests` cover the pure parts.
- With the stack, API and Worker running, `.\docker\ui-live-check.ps1` passes both checks and the agent has looked at the screenshots; with the API stopped it fails with a clear message and exit 1.
- AGENTS.md: the command, the "copy this" row for a new check, and that UI items are verified with it. `docker/README.md` mentions the script.
- Definition of done in AGENTS.md passes.

**Notes from implementing (2026-12-18):**
- `HeadlessUnitTestSession.Dispose()` never returned when called from `Main` after the run (window closed, report printed), so the process hung. The session is left undisposed; the process ends right after.
- Polling with `Task.Delay(…, TimeProvider)` can't be tested with `FakeTimeProvider.AutoAdvanceAmount` (the clock only moves when read, so the delay never fires and `dotnet test` hangs until killed). `LiveUploadTests` advance the clock themselves (`RunWithClockAsync`).
- Live runs: both checks pass in about 6 s (thumbnail centre pixels (173,216,230) and (144,238,144)); with the API stopped it prints "FAIL setup: The API at http://localhost:5233/ cannot be reached." and exits 1; an unknown `-Only` exits 2.

**Out of scope:** running it in CI; Linux; checks for sign-in through the real Keycloak dialog (WebView2) and the page drawing in WebView2.
