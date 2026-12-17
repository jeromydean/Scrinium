# UI-5: Headless UI tests for the desktop client

**PLAN item:** Roadmap §1, UI-5 (moved ahead of UI-4 by the user, 2026-12-17). **Status:** done 2026-12-17 (see docs/HISTORY.md). Needs TEST-3 first.

**Goal:** `dotnet test` drives the real desktop views without a window, using Avalonia's headless platform. Each later client step (UI-4, UI-2, UI-3, UI-1) adds window-level tests here instead of relying on a manual check, and a test can save a screenshot of a view for the user or agent to look at.

**Decisions already made (don't revisit):**
- **New project `tests/Scrinium.Desktop.Tests`** (in `Scrinium.slnx`), referencing `src/Scrinium.Desktop`. It uses `Avalonia.Headless.XUnit` **12.2.2** (MIT, approved by the user 2026-12-17), plus the same xUnit v3 3.2.2, runner and test SDK as every other test project after TEST-3, and `Moq`.
- **Headless setup:** one assembly-level `[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]`. `TestAppBuilder.BuildAvaloniaApp()` configures the real `App` (parameterless constructor, so no services and no API calls) with `UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })` and `UseSkia()`, so frames can be captured. Tests are `[AvaloniaFact]` / `[AvaloniaTheory]`, which run on the Avalonia UI thread.
- **What the tests drive:** a real `MainWindow` with a real `MainWindowViewModel`. Only `IScriniumApiClient` is mocked (Moq), just like `MainWindowViewModelTests`. No network or real API, and `App`'s composition root is not used. Controls are found by `x:Name`. Add `x:Name="StatusText"`, `x:Name="CheckAgainButton"` and `x:Name="CheckingIndicator"` to `MainWindow.axaml`.
- **Screenshots:** a helper `ViewCapture.SavePng(Window window, string name)` renders the window with `CaptureRenderedFrame()` and writes `<test output dir>/screenshots/<name>.png`. Only the test's own output directory, never the repo. Screenshots are an aid; tests assert on controls, never on pixels.
- **Where it runs:** in plain `dotnet test`, on Windows and in CI later (OPS-1). The headless platform needs no display.

**Done when:**
- `tests/Scrinium.Desktop.Tests` exists, is in `Scrinium.slnx`, and runs in `dotnet test`.
- `MainWindowTests` (headless):
  - `StatusText` shows each status's sentence after the window is shown and the check finishes (theory over the four `ApiStatus` values).
  - Clicking "Check again" (`Button.Command.Execute`, or a raised click) runs the probe again; verify the second `ProbeAsync` call.
  - `CheckingIndicator` is visible while a probe is pending (a `TaskCompletionSource`) and hidden after it completes.
  - The window's title is "Scrinium".
- `MainWindowTests.Screenshot_SignInRequired_SavesPng` writes `screenshots/main-window-sign-in-required.png` and asserts the file exists and isn't empty. The agent opens the PNG and describes it in the final reply.
- `docs/ARCHITECTURE.md` (client testing) and the AGENTS.md "Copy these files" table get a row: "Avalonia view (headless)" → `MainWindow.axaml` and `tests/Scrinium.Desktop.Tests/MainWindowTests.cs`.
- Definition of done in AGENTS.md passes.

**Files:** `tests/Scrinium.Desktop.Tests/` (new: `.csproj`, `TestAppBuilder.cs`, `ViewCapture.cs`, `MainWindowTests.cs`), `src/Scrinium.Desktop/Views/MainWindow.axaml` (names only), `Scrinium.slnx`, `AGENTS.md`, `docs/ARCHITECTURE.md`.

**Out of scope:** testing `App`'s composition root or `Program` (needs the real platform), pixel or snapshot comparisons, the WebView (not available headless), sign-in (UI-4), and changing the window's layout or behavior.